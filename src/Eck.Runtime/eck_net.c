/*
 * A game together over the network (spec §16): two to four copies of the game, each with its own player in the same level.
 *
 * Nobody counts the whole world for everybody. The physics of the game is not the same from one computer to another, so every game counts the body of its own player —
 * he answers at once — and the one who has begun, the host, counts the creatures and the things. A body another game counts is here a true character of the
 * game whose parts are put where the snapshots of its pose have them, as a clip of the project's own is played (eck_motions.c): it stands in the way,
 * pushes, holds its sword, is seen by the creatures.
 *
 * Nothing here happens without the file eck_net.txt next to the exe, and nothing on another build: the places are compared first. The kit's own test begins the game at once (lines «host», «join»);
 * in a copy with mods the file only allows it («menu»), and it is begun out of the first menu of the game (eck_menu.c). Till then nothing of the game's is led away.
 *
 * The research: research/evidence/net_report.md.
 */
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include "eck_net.h"
#include "eck_menu.h"
#include "eck_mods.h"
#include "eck_moves.h"
#include "eck_slots.h"
#include "eck_sky.h"
#include "eck_turns.h"

#define PARTS 48                /* the most parts of a body of any race */
#define THINGS 3
#define BLADES 2                /* what he strikes with at a time */
#define KEPT 16
#define MAX_PUPPETS 264
#define COMING MAX_PLAYERS      /* after the players: those who are made anew, with another look; then the creatures of the host */
#define CREATURES (2 * MAX_PLAYERS)
#define HOT 0x10000             /* +0xC of a weapon: it wounds whom it meets */
#define TOUCHES_NOTHING 0x900   /* +8 of a body: no other body (0x800), none of what is built (0x100) */
#define MOST_RECORD 0x8000
#define MOST_ITEM 0x4000
#define MOST_CARRIED 40
#define MOST_LOOK 0x20000
#define ACTORS 0x569E80
#define CREATE 0x4EF350

static const Site Places[] = {
    {"Writer", 0x1140A0, 24, "55 48 89 E5 48 8D A4 24 60 FF FF FF 48 89 5D 80 48 89 7D 88 48 89 75 90"},
    {"Reader", 0x115450, 24, "53 57 56 41 54 41 55 41 56 41 57 48 8D 64 24 B0 48 89 4C 24 40 48 89 D3"},
    {"Actor", 0x132430, 24, "53 56 48 8D 64 24 A8 48 89 CA 31 F6 48 8B 0D FD D7 3B 00 48 8B 05 F6 D7"},
    {"Adds", 0x1B9FA0, 24, "55 48 89 E5 48 8D 64 24 A0 48 89 4D E8 89 55 F8 4C 89 45 F0 C6 45 E4 00"},
    {"Follow", 0x162740, 24, "53 48 8D 64 24 A0 66 0F 7F 74 24 40 66 44 0F 7F 44 24 50 48 89 CB 0F 28"},
    {"Joints", 0x89D80, 24, "53 57 56 41 54 41 55 41 56 41 57 48 8D A4 24 40 FF FF FF 66 0F 7F B4 24"},
    {"Zone", 0xAF630, 24, "53 57 56 48 8D 64 24 D0 48 89 CB 48 8B 7B 28 48 8B 73 60 F3 0F 10 87 B4"},
    {"Leaves", 0xAF590, 24, "C7 81 00 02 00 00 00 00 00 00 4C 8B 49 28 49 83 B9 A0 09 00 00 00 74 18"},
    {"SceneRemove", 0x5BED0, 24, "53 56 48 8D 64 24 D8 48 89 D3 44 89 C6 44 8B 81 D4 03 00 00 49 63 C0 48"},
    {"GetMem", 0xED70, 24, "53 48 8D 64 24 E0 48 89 CB 48 89 D1 FF 15 96 C7 29 00 48 89 03 90 48 8D"},
    {"FreeMem", 0xEDD0, 24, "48 8D 64 24 D8 FF 15 45 C7 29 00 90 48 8D 64 24 28 C3 00 00 00 00 00 00"},
    {"Queue", 0x1A890, 24, "53 57 56 48 8D 64 24 E0 48 89 CB 48 89 D6 4C 89 C7 48 83 BB 08 08 00 00"},
    {"Blows", 0x1592D0, 24, "53 56 48 8D 64 24 D8 48 89 CB 89 D6 83 BB 18 0C 00 00 00 76 13 48 89 D9"},
    {"MotionEnd", 0x179DE0, 24, "53 48 8D 64 24 E0 48 89 CB 31 D2 48 C7 83 30 12 00 00 00 00 00 00 48 89"},
    {"Snapshot", 0x1794F0, 24, "53 57 56 41 54 41 55 48 8D 64 24 80 48 89 CB 8B 83 10 09 00 00 67 8D 70"},
    {"Blow", 0x159A60, 24, "55 48 89 E5 48 8D A4 24 90 FE FF FF 48 89 9D C0 FE FF FF 66 0F 7F B5 E0"},
    {"WeaponEnd", 0x157220, 24, "48 89 C8 EB 0D 0F 1F 00 48 8B 90 38 04 00 00 48 8B 02 83 B8 30 04 00 00"},
    {"Blood", 0x1000E0, 24, "55 48 89 E5 48 8D A4 24 50 FF FF FF 48 89 9D 78 FF FF FF 48 89 7D 80 48"},
    {"SoundAt", 0xCD390, 24, "55 48 89 E5 48 8D 64 24 90 48 89 5D B0 48 89 7D B8 48 89 75 C0 4C 89 65"},
    {"SoundKept", 0xCD1D0, 24, "55 48 89 E5 48 8D 64 24 80 48 89 5D A8 48 89 7D B0 48 89 75 B8 4C 89 65"},
    {"SoundTwo", 0xCCF60, 24, "55 48 89 E5 48 8D 64 24 90 48 89 5D B0 48 89 7D B8 48 89 75 C0 4C 89 65"},
    {"Narrator", 0x1C2D60, 24, "53 48 8D 64 24 E0 48 89 CB 8B 05 C1 72 3A 00 83 E8 01 85 C0 0F 8C 66 00"},
    {"SoundSet", 0xCCB60, 24, "55 48 89 E5 48 8D 64 24 90 48 89 5D B8 48 89 4D F8 48 8D 05 28 72 1E 00"},
    {"ItemIndex", 0x104660, 24, "53 57 56 B8 FF FF FF FF 45 31 DB 44 8B 41 08 41 83 E8 01 EB 4E 0F 1F 00"},
    {"ItemNumber", 0x104580, 24, "B8 01 00 00 00 8B 51 08 83 EA 01 85 D2 7C 49 41 B8 FF FF FF FF 0F 1F 00"},
    {"ItemAdd", 0x1046F0, 24, "55 48 89 E5 48 8D 64 24 A0 48 89 4D E8 89 55 F8 4C 89 45 F0 C6 45 E4 00"},
    {"ActorGone", 0x1BA430, 24, "53 56 48 8D 64 24 C8 48 89 CB E8 81 FF FF FF 89 C6 85 F6 0F 8C 81 00 00"},
    {"ItemGone", 0x102520, 24, "53 57 56 48 8D 64 24 C0 89 CB 89 D8 25 00 00 00 80 76 09 48 8B 35 F6 D3"},
    {"Travel", 0x1250E0, 24, "53 57 56 41 54 48 8D 64 24 D8 48 89 CB 40 30 F6 83 3D 79 AE 3C 00 00 0F"},
    {"OutOfBody", 0x1E5AD0, 24, "53 57 56 41 54 48 8D 64 24 D8 48 89 CB 8B 83 A4 0D 00 00 67 8D 70 FF 85"},
    {"ItemData", 0x1048E0, 24, "55 48 89 E5 48 8D 64 24 B0 48 89 5D D0 48 89 4D E8 89 55 F8 4C 89 45 F0"},
};

/* what is in the hands: bodies of the same kind as the parts, without a bone: of the right hand, of the left, a shield */
static const DWORD Held[THINGS] = {0xE88, 0xE90, 0xBF8};

/* ------------------------------------------------------------------ a snapshot of a body */

typedef struct
{
    DWORD time, state;              /* the clock of the world it was taken in; what he does (+0xDF4) */
    BYTE slot, things, parts;       /* the sequence he plays (+0x9B8); which of the three things there are; how many parts he has */
    float phase, yaw, place[3];     /* how far the sequence is; where he looks; the pelvis */
    float feet[3], eyes[3];         /* where he stands (+0xADC), where others look at him (+0xB34): from the pelvis */
    float left[4];                  /* health, vigour, focus; the whole of the health */
    float turn[PARTS][4];
    float at[THINGS][3], thing[THINGS][4];  /* from the pelvis; turns */
    /* a blow: how many of his weapons take part (0 — there is none), which of them wound now, which is the first; its kind (+0x1068), its force (+0x129C), the ways of the weapons */
    BYTE blades, hot, first, kind;
    BYTE film;                      /* a clip of the project's leads him: whom his limbs meet, is told by his own game */
    BYTE posture;                   /* POSTURE_EVADES, POSTURE_GUARDS: the two high bits of the byte that counts his parts */
    float power, way[BLADES][3];
} Shot;

#define SHOT_HEAD 47
#define SHOT_MOST (SHOT_HEAD + PARTS * 6 + THINGS * 12 + 4 + BLADES * 6)

static BYTE *BladeOf(BYTE *who, int i)
{
    BYTE *held = i < (int)U32AT(who, 0x920) ? PTRAT(who, 0x928 + i * 8) : NULL;
    return held ? ((BYTE * (*)(BYTE *)) GAME(0x157220))(held) : NULL;
}

static int ReadBody(BYTE *who, Shot *s)
{
    int n = (int)U32AT(who, 0x910), i, k;
    /* (+0x4C8 is 0 of one who lies without feeling: his body is there all the same) */
    if (n < 2 || n > PARTS)
        return 0;
    memset(s, 0, sizeof *s);
    s->time = SIM_NOW();
    s->state = U32AT(who, 0xDF4);
    s->film = (BYTE)MotionLed(who);
    s->posture = (BYTE)((MotionEvades(who) ? POSTURE_EVADES : 0) | (MotionGuarded(who) > 0.4f ? POSTURE_GUARDS : 0));
    s->slot = (BYTE)U32AT(who, 0x9B8);
    s->phase = F32AT(who, 0xA28);
    s->yaw = atan2f(F32AT(who, 0xA48), F32AT(who, 0xA50));
    s->parts = (BYTE)n;
    memcpy(s->place, who + 0x2C4, 12);
    for (i = 0; i < 3; i++)
    {
        s->feet[i] = F32AT(who, 0xADC + i * 4) - s->place[i];
        s->eyes[i] = F32AT(who, 0xB34 + i * 4) - s->place[i];
    }
    s->left[0] = F32AT(who, 0xD5C);
    s->left[1] = F32AT(who, 0xD58);
    s->left[2] = F32AT(who, 0xD74);
    s->left[3] = F32AT(who, 0x103C);
    for (i = 0; i < n; i++)
        OfRows((float *)(PTRAT(PTRAT(who, 0x918), i * 8) + 0x2A0), s->turn[i]);
    for (i = 0; i < THINGS; i++)
    {
        BYTE *t = PTRAT(who, Held[i]);
        if (!t || PTRAT(t, 0x580) != who || (int)U32AT(t, 0x468) >= 0 || (i > 0 && t == PTRAT(who, Held[0])) || (i > 1 && t == PTRAT(who, Held[1])))
            continue;
        s->things |= (BYTE)(1 << i);
        for (k = 0; k < 3; k++)
            s->at[i][k] = F32AT(t, 0x2C4 + k * 4) - s->place[k];
        OfRows((float *)(t + 0x2A0), s->thing[i]);
    }
    n = (int)U32AT(who, 0x970);
    if (s->state == 2 && n > 0 && n <= BLADES)
    {
        s->blades = (BYTE)n;
        s->first = n > 1 && PTRAT(who, 0x988) == PTRAT(who, 0x930);
        s->kind = (BYTE)U32AT(who, 0x1068);
        s->power = F32AT(who, 0x129C);
        for (i = 0; i < n; i++)
        {
            BYTE *blade = PTRAT(who, 0x978 + i * 8);
            if (blade && (U32AT(blade, 0xC) & HOT))
                s->hot |= (BYTE)(1 << i);
            memcpy(s->way[i], who + 0x948 + i * 16, 12);
        }
    }
    return 1;
}

/* a turn in six bytes: which of the four is the greatest, the other three by 15 bits (a step of 0.0025 of a degree) */
BYTE *PutTurn(BYTE *p, const float q[4])
{
    int big = 0, i;
    unsigned __int64 v;
    float sign;
    for (i = 1; i < 4; i++)
        if (fabsf(q[i]) > fabsf(q[big]))
            big = i;
    sign = q[big] < 0 ? -1.0f : 1.0f;
    v = (unsigned)big;
    for (i = 0; i < 4; i++)
        if (i != big)
        {
            int n = (int)floorf((q[i] * sign * 0.70710678f + 0.5f) * 32767 + 0.5f);
            v = v << 15 | (unsigned)(n < 0 ? 0 : n > 32767 ? 32767 : n);
        }
    memcpy(p, &v, 6);
    return p + 6;
}

const BYTE *GetTurn(const BYTE *p, float q[4])
{
    unsigned __int64 v = 0;
    int big, i, shift = 30;
    float sum = 0;
    memcpy(&v, p, 6);
    big = (int)(v >> 45 & 3);
    for (i = 0; i < 4; i++)
        if (i != big)
        {
            q[i] = ((float)(v >> shift & 0x7FFF) / 32767 - 0.5f) * 1.41421356f;
            sum += q[i] * q[i];
            shift -= 15;
        }
    q[big] = sum < 1 ? sqrtf(1 - sum) : 0;
    return p + 6;
}

static BYTE *Put16(BYTE *p, float v, float times)
{
    float n = floorf(v * times + 0.5f);
    short s = (short)(n < -32767 ? -32767 : n > 32767 ? 32767 : n);
    memcpy(p, &s, 2);
    return p + 2;
}

static const BYTE *Get16(const BYTE *p, float *v, float times)
{
    short s;
    memcpy(&s, p, 2);
    *v = s / times;
    return p + 2;
}

static int Pack(const Shot *s, BYTE *out)
{
    BYTE *p = out;
    int i, k;
    memcpy(p, &s->time, 4);
    memcpy(p + 4, &s->state, 4);
    p[8] = s->slot;
    p[9] = (BYTE)(s->things | s->film << 3 | s->blades << 4);
    p[10] = (BYTE)(s->parts | s->posture >> 1 << 6);
    p = Put16(p + 11, s->phase, 4096);
    p = Put16(p, s->yaw, 10000);
    memcpy(p, s->place, 12);
    p += 12;
    for (i = 0; i < 3; i++)
        p = Put16(p, s->feet[i], 60);
    for (i = 0; i < 3; i++)
        p = Put16(p, s->eyes[i], 60);
    for (i = 0; i < 4; i++)
        p = Put16(p, s->left[i], 8192);
    for (i = 0; i < s->parts; i++)
        p = PutTurn(p, s->turn[i]);
    for (i = 0; i < THINGS; i++)
        if (s->things & 1 << i)
        {
            for (k = 0; k < 3; k++)
                p = Put16(p, s->at[i][k], 60);
            p = PutTurn(p, s->thing[i]);
        }
    if (s->blades)
    {
        *p++ = (BYTE)(s->hot | s->first << 4);
        *p++ = s->kind;
        p = Put16(p, s->power, 1000);
        for (i = 0; i < s->blades; i++)
            for (k = 0; k < 3; k++)
                p = Put16(p, s->way[i][k], 500);
    }
    return (int)(p - out);
}

/* how many bytes it took; 0 — it is not whole, or has what cannot be */
static int Unpack(const BYTE *in, int size, Shot *s)
{
    const BYTE *p = in;
    int i, k, n;
    if (size < SHOT_HEAD)
        return 0;
    memset(s, 0, sizeof *s);
    memcpy(&s->time, p, 4);
    memcpy(&s->state, p + 4, 4);
    s->slot = p[8];
    s->things = p[9] & 7;
    s->film = p[9] >> 3 & 1;
    s->blades = p[9] >> 4;
    s->parts = p[10] & 63;
    s->posture = (BYTE)(p[10] >> 6 << 1);
    if (s->parts < 2 || s->parts > PARTS || s->blades > BLADES)
        return 0;
    for (n = SHOT_HEAD + s->parts * 6 + (s->blades ? 4 + s->blades * 6 : 0), i = 0; i < THINGS; i++)
        n += s->things & 1 << i ? 12 : 0;
    if (size < n)
        return 0;
    p = Get16(p + 11, &s->phase, 4096);
    p = Get16(p, &s->yaw, 10000);
    memcpy(s->place, p, 12);
    p += 12;
    for (i = 0; i < 3; i++)
        if (!(fabsf(s->place[i]) < 1e6f))
            return 0;
    for (i = 0; i < 3; i++)
        p = Get16(p, &s->feet[i], 60);
    for (i = 0; i < 3; i++)
        p = Get16(p, &s->eyes[i], 60);
    for (i = 0; i < 4; i++)
        p = Get16(p, &s->left[i], 8192);
    for (i = 0; i < s->parts; i++)
        p = GetTurn(p, s->turn[i]);
    for (i = 0; i < THINGS; i++)
        if (s->things & 1 << i)
        {
            for (k = 0; k < 3; k++)
                p = Get16(p, &s->at[i][k], 60);
            p = GetTurn(p, s->thing[i]);
        }
    if (s->blades)
    {
        s->hot = p[0] & 15;
        s->first = p[0] >> 4 & 1;
        s->kind = p[1];
        p = Get16(p + 2, &s->power, 1000);
        for (i = 0; i < s->blades; i++)
            for (k = 0; k < 3; k++)
                p = Get16(p, &s->way[i][k], 500);
    }
    return (int)(p - in);
}

/* ------------------------------------------------------------------ a body that is led */

typedef struct
{
    LONG used;
    int creature;                   /* the host's; else another player's */
    DWORD id;                       /* the number of the player's place, or of the creature in its level */
    BYTE *who, *part[PARTS], *thing[THINGS];
    int parts, parent[PARTS];
    signed char of_bone[64];        /* which part has this bone */
    Shot shots[KEPT];               /* a ring; the newest is at (count - 1) & (KEPT - 1) */
    unsigned count;
    double play;                    /* the moment of the other world that is shown now */
    DWORD last, heard;
    int playing, posed, delay, fresh;   /* posed: 1 — for the first time, 2 — he was at the step before as well */
    int leaving;                    /* he is on his way out: so many steps more he stands out of everybody's reach */
    float off;                      /* how far from the pose the body was held at the last step, centimetres */
    float pose[PARTS + THINGS][4][3], place[3], shift[3];
    float put[PARTS + THINGS][3], give[PARTS + THINGS][3];  /* the middle of a part as it was put at the last step, and how far it has given way to whoever runs into it */
    float weight[PARTS];            /* one through the mass of his parts */
    int light;                      /* a clip leads him: he moves nobody here (the same in his own game) */
    int posture;                    /* how he holds himself there (NetPosture) */
    /* the blow he does: which of his weapons wound now, which have met somebody already */
    int blow, slot;
    float phase;
    BYTE heated, spent;
    /* while the character is being made */
    BYTE *volatile record;
    BYTE *look;
    int look_size;
    DWORD asked;
} Puppet;

static Puppet *g_puppets;           /* MAX_PUPPETS; the first MAX_PLAYERS are the players by their places */
static volatile LONG g_led;         /* how many bodies are led now */
static int g_wanted;
static int g_by_mod;             /* 1 - only while the mod of it is switched on */
static int g_offered, g_offered_port, g_offered_most;    /* the menu may begin a game: with this port, for so many */
static volatile LONG g_over;        /* it has been ended from the menu while a level is played: the thread of the world does the rest */
static BYTE *g_scene;

/* whose puppet a character is, by his address: every part of every body asks at every step */
#define FINDS 2048
static short g_find[FINDS];
static unsigned Finds(const BYTE *who) { return (unsigned)((ULONG_PTR)who >> 4) * 2654435761u >> 21; }

static void Remember(void)
{
    static short fresh[FINDS];
    int i, n = 0;
    memset(fresh, 0, sizeof fresh);
    for (i = 0; i < MAX_PUPPETS; i++)
        if (g_puppets[i].used && g_puppets[i].who)
        {
            unsigned k = Finds(g_puppets[i].who);
            while (fresh[k])
                k = (k + 1) & (FINDS - 1);
            fresh[k] = (short)(i + 1);
            n++;
        }
    memcpy(g_find, fresh, sizeof fresh);
    InterlockedExchange(&g_led, n);
}

static Puppet *PuppetOf(const BYTE *who)
{
    unsigned k = Finds(who);
    for (; g_find[k]; k = (k + 1) & (FINDS - 1))
        if (g_puppets[g_find[k] - 1].who == who)
            return &g_puppets[g_find[k] - 1];
    return NULL;
}

static const Shot *Newest(const Puppet *p) { return p->count ? &p->shots[(p->count - 1) & (KEPT - 1)] : NULL; }

static void Take(Puppet *p, const Shot *s)
{
    const Shot *last = Newest(p);
    /* one that comes late is of no use: a newer one has been shown */
    if (last && (int)(s->time - last->time) <= 0)
    {
        if ((int)(last->time - s->time) < 2000)
            return;
        /* the other world has begun its clock anew */
        p->count = 0;
        p->playing = 0;
    }
    p->shots[p->count & (KEPT - 1)] = *s;
    p->count++;
    p->heard = GetTickCount();
}

/* the pose between two snapshots at the moment that is shown */
static int Between2(const Puppet *p, Shot *out)
{
    unsigned have = p->count < KEPT ? p->count : KEPT, k;
    const Shot *a, *b;
    float u;
    int i, j;
    if (!have)
        return 0;
    for (k = 1; k < have && (double)p->shots[(p->count - 1 - k) & (KEPT - 1)].time > p->play; k++)
        ;
    if (k >= have)
    {
        *out = p->shots[(p->count - have) & (KEPT - 1)];
        return 1;
    }
    a = &p->shots[(p->count - 1 - k) & (KEPT - 1)];
    b = &p->shots[(p->count - k) & (KEPT - 1)];
    u = b->time != a->time ? (float)((p->play - a->time) / (double)(b->time - a->time)) : 1;
    u = u < 0 ? 0 : u > 1 ? 1 : u;
    *out = *b;
    if (a->parts != b->parts)
        return 1;
    for (i = 0; i < 3; i++)
    {
        out->place[i] = a->place[i] + (b->place[i] - a->place[i]) * u;
        out->feet[i] = a->feet[i] + (b->feet[i] - a->feet[i]) * u;
        out->eyes[i] = a->eyes[i] + (b->eyes[i] - a->eyes[i]) * u;
    }
    out->yaw = a->yaw + Wrap(b->yaw - a->yaw) * u;
    for (i = 0; i < b->parts; i++)
        Between(a->turn[i], b->turn[i], u, out->turn[i]);
    for (i = 0; i < THINGS; i++)
        if (a->things & b->things & 1 << i)
        {
            for (j = 0; j < 3; j++)
                out->at[i][j] = a->at[i][j] + (b->at[i][j] - a->at[i][j]) * u;
            Between(a->thing[i], b->thing[i], u, out->thing[i]);
        }
    if (a->slot == b->slot && b->phase > a->phase)
        out->phase = a->phase + (b->phase - a->phase) * u;
    /* what he does begins and ends with the snapshot that tells of it */
    out->state = a->state;
    out->film = a->film;
    out->posture = a->posture;
    out->slot = a->slot;
    out->blades = a->blades;
    out->hot = a->hot;
    out->first = a->first;
    out->kind = a->kind;
    out->power = a->power;
    memcpy(out->way, a->way, sizeof out->way);
    return 1;
}

void Points(BYTE *body, const float rows[9], const float place[3], float out[4][3])
{
    int k, i;
    for (k = 0; k < 4; k++)
    {
        Turned((float *)(body + 0x58 + k * 12), rows, out[k]);
        for (i = 0; i < 3; i++)
            out[k][i] += place[i];
    }
}

/* where every part of him and what he holds is to be at this step; the length of the bones is his own */
static void Pose(Puppet *p, const Shot *s)
{
    float rows[PARTS][9], places[PARTS][3];
    int i, k;
    for (i = 0; i < p->parts; i++)
    {
        BYTE *part = p->part[i];
        Rows(s->turn[i], rows[i]);
        if (p->parent[i] < 0)
            for (k = 0; k < 3; k++)
                places[i][k] = s->place[k] + p->shift[k] ;
        else
        {
            Turned((float *)(part + 0x300), rows[p->parent[i]], places[i]);
            for (k = 0; k < 3; k++)
                places[i][k] += places[p->parent[i]][k];
        }
        Points(part, rows[i], places[i], p->pose[i]);
    }
    for (i = 0; i < THINGS; i++)
    {
        BYTE *t = PTRAT(p->who, Held[i]);
        p->thing[i] = NULL;
        if ((s->things & 1 << i) && t && PTRAT(t, 0x580) == p->who && (int)U32AT(t, 0x468) < 0)
        {
            float m[9], at[3];
            Rows(s->thing[i], m);
            for (k = 0; k < 3; k++)
                at[k] = places[0][k] + s->at[i][k];
            Points(t, m, at, p->pose[PARTS + i]);
            p->thing[i] = t;
        }
    }
    memcpy(p->place, places[0], 12);
    p->posed = p->posed ? 2 : 1;
}

/* what the rest of the game reads of him: what is left of him, what he does; the blow he strikes. The weapons of the host's creatures wound here whom they meet here: it is this game
   that shows their blow to this player, and he parries what he sees. What other players' weapons meet, their own games tell */
static void States(Puppet *p, const Shot *s)
{
    BYTE *who = p->who;
    int i;
    F32AT(who, 0xD5C) = s->left[0];
    F32AT(who, 0xD58) = s->left[1];
    F32AT(who, 0xD74) = s->left[2];
    if (s->left[3] > 0)
        F32AT(who, 0x103C) = s->left[3];
    who[0x1318] = 1;            /* no blow here kills him: that is told */
    for (i = 0; i < 3; i++)
    {
        F32AT(who, 0xADC + i * 4) = p->place[i] + s->feet[i];
        F32AT(who, 0xB34 + i * 4) = p->place[i] + s->eyes[i];
    }
    p->posture = s->posture | (s->film ? POSTURE_FILM : 0);
    if (s->film != p->light)
    {
        p->light = s->film;
        for (i = 0; i < p->parts; i++)
            F32AT(p->part[i], 0x54) = p->weight[i] * (p->light ? 400 : 1);
    }
    U32AT(who, 0xDF4) = s->state;
    U32AT(who, 0x9B8) = s->slot;
    F32AT(who, 0xA28) = s->phase;
    if (s->blades)
    {
        if (!p->blow || s->slot != p->slot || s->phase < p->phase - 0.02f)
        {
            p->spent = 0;
            U32AT(who, 0x1018) = 0;
        }
        p->blow = 1;
        p->slot = s->slot;
        p->phase = s->phase;
        p->heated = p->creature ? s->hot & ~p->spent : 0;
        U32AT(who, 0x970) = s->blades;
        U32AT(who, 0x1068) = s->kind;
        F32AT(who, 0x129C) = s->power;
        if (U32AT(who, 0x920) > s->first)
            PTRAT(who, 0x988) = PTRAT(who, 0x928 + s->first * 8);
        for (i = 0; i < s->blades; i++)
        {
            BYTE *blade = BladeOf(who, i);
            float *way = (float *)(who + 0x948 + i * 16);
            PTRAT(who, 0x978 + i * 8) = blade;
            memcpy(way, s->way[i], 12);
            way[3] = way[0] * way[0] + way[1] * way[1] + way[2] * way[2];
            if (blade)
                U32AT(blade, 0xC) = p->heated & 1 << i ? U32AT(blade, 0xC) | HOT : U32AT(blade, 0xC) & ~HOT;
        }
    }
    else if (p->blow)
    {
        for (i = 0; i < BLADES; i++)
        {
            BYTE *blade = BladeOf(who, i);
            if (blade)
                U32AT(blade, 0xC) &= ~HOT;
        }
        U32AT(who, 0x970) = 0;
        p->blow = 0;
        p->heated = p->spent = 0;
    }
}

/* he goes through everything and everybody, and they through him */
static void Thin(Puppet *p, int on)
{
    int i;
    for (i = 0; i < p->parts; i++)
        U32AT(p->part[i], 8) = on ? U32AT(p->part[i], 8) | TOUCHES_NOTHING : U32AT(p->part[i], 8) & ~TOUCHES_NOTHING;
    for (i = 0; i < THINGS; i++)
    {
        BYTE *t = PTRAT(p->who, Held[i]);
        if (t && PTRAT(t, 0x580) == p->who && (int)U32AT(t, 0x468) < 0)
            U32AT(t, 8) = on ? U32AT(t, 8) | TOUCHES_NOTHING : U32AT(t, 8) & ~TOUCHES_NOTHING;
    }
}

static void Face(BYTE *who, float yaw)
{
    float s = sinf(yaw), c = cosf(yaw), *m = (float *)(who + 0x9F0);
    F32AT(who, 0xA48) = F32AT(who, 0xA54) = s;
    F32AT(who, 0xA4C) = F32AT(who, 0xA58) = 0;
    F32AT(who, 0xA50) = F32AT(who, 0xA5C) = c;
    F32AT(who, 0xAD4) = yaw;
    m[0] = c;
    m[1] = 0;
    m[2] = -s;
    m[3] = 0;
    m[4] = 1;
    m[5] = 0;
    m[6] = s;
    m[7] = 0;
    m[8] = c;
}

static void Fault(const char *where)
{
    Log("net fault %s", where);
    g_led = 0;
}

static void Step(Puppet *p)
{
    BYTE *who = p->who;
    const Shot *newest;
    DWORD now = SIM_NOW(), passed;
    Shot s;
    passed = now - p->last;
    p->last = now;
    if (passed > 100)
        passed = 12;
    newest = Newest(p);
    if (p->posed)
        p->off = fabsf(F32AT(who, 0x2C4) - p->place[0]) + fabsf(F32AT(who, 0x2CC) - p->place[2]);
    if (newest)
    {
        double want = (double)newest->time - p->delay, lack;
        if (!p->playing)
        {
            p->play = want;
            p->playing = 1;
        }
        p->play += passed;
        lack = want - p->play;
        /* the two clocks go side by side: what comes unevenly is made even, and only a long stop is jumped over */
        p->play = lack > 400 || lack < -400 ? want : p->play + lack * 0.03;
        if (p->play > newest->time)
            p->play = newest->time;
        if (Between2(p, &s))
        {
            if (p->fresh > 0 && --p->fresh == 0 && !p->leaving && !(p >= &g_puppets[COMING] && p < &g_puppets[CREATURES]))
                Thin(p, 0);
            if (s.parts != p->parts)
                return;
            Pose(p, &s);
            States(p, &s);
            F32AT(who, 0x12B0) = 1;
            who[0x12EE] = 0;
            Face(who, s.yaw);
        }
    }
    ((void (*)(BYTE *, float *, float))GAME(0x162740))(who, (float *)(who + 0x2C4), 0);
    if (PTRAT(who, 0xD40))
        ((void (*)(BYTE *))GAME(0xAF630))(PTRAT(who, 0xD40));
}

/* in the place of the game's step of a character: 1 — he is led, his own mind and muscles do nothing */
int PuppetStep(BYTE *who)
{
    Puppet *p = g_led ? PuppetOf(who) : NULL;
    if (!p)
        return 0;
    __try
    {
        Step(p);
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Fault("step");
    }
    return 1;
}

/* A body led by a stream of poses would push like a wall that moves: nothing could stop it, and whoever it ran into flew off. So what has pushed a part of it aside at a step is not all taken back at
   the next one: it gives way as a body of that weight does, and comes back when nobody is in its way (0.9.68). The two games count the same meeting each from its own side, and in both of them each
   of the two takes his share of it */
static void Gives(Puppet *p, int b, const BYTE *part, float out[4][3])
{
    float now[3] = {0, 0, 0}, want[3] = {0, 0, 0}, far_, most = b < PARTS ? 20.0f : 12.0f;
    int k, i;
    for (k = 0; k < 4; k++)
        for (i = 0; i < 3; i++)
        {
            now[i] += F32AT(part, 0x120 + k * 12 + i * 4) / 4;
            want[i] += p->pose[b][k][i] / 4;
        }
    /* (the floor holds the feet up: that is no push) */
    for (i = 0; i < 3; i += 2)
        p->give[b][i] = p->posed > 1 ? (p->give[b][i] + now[i] - p->put[b][i]) * 0.8f : 0;
    far_ = sqrtf(p->give[b][0] * p->give[b][0] + p->give[b][2] * p->give[b][2]);
    if (!(far_ > 0.3f && far_ < 200))
        p->give[b][0] = p->give[b][2] = 0;
    else if (far_ > most)
    {
        p->give[b][0] *= most / far_;
        p->give[b][2] *= most / far_;
    }
    for (k = 0; k < 4; k++)
    {
        out[k][0] = p->pose[b][k][0] + p->give[b][0];
        out[k][1] = p->pose[b][k][1];
        out[k][2] = p->pose[b][k][2] + p->give[b][2];
    }
    p->put[b][0] = want[0] + p->give[b][0];
    p->put[b][1] = want[1];
    p->put[b][2] = want[2] + p->give[b][2];
}

/* after the game has moved a part, or a thing in a hand */
void PuppetMove(BYTE *part)
{
    float to[4][3];
    Puppet *p = g_led ? PuppetOf(PTRAT(part, 0x580)) : NULL;
    int b, i;
    if (!p || !p->posed)
        return;
    b = (int)U32AT(part, 0x468);
    b = b >= 0 && b < 64 ? p->of_bone[b] : -1;
    for (i = 0; i < THINGS && b < 0; i++)
        if (p->thing[i] == part)
            b = PARTS + i;
    if (b < 0)
        return;
    Gives(p, b, part, to);
    memcpy(part + 0xF0, to, 48);
    if (p->fresh > 0)
    {
        /* he has just been put here: he has not flown from the place and the pose he was made in */
        memcpy(part + 0x120, p->pose[b], 48);
        memcpy(part + 0x150, p->pose[b], 48);
    }
}

/* 1 — only the joints hold him: his muscles and his feet on the floor do not */
int PuppetHolds(BYTE *part)
{
    Puppet *p = g_led ? PuppetOf(PTRAT(part, 0x580)) : NULL;
    return p && p->posed;
}

/* ------------------------------------------------------------------ a character is made, and taken away */

typedef struct
{
    void *table;
    BYTE *data;
    DWORD size, room, flags, rest;
    BYTE *at;
} Stream;

/* the things of the game: the base every copy has, the base of a save (the bit 0x80000000 of a number), that of a level (0x40000000). A weapon somebody holds is of a save: the game
   has made it out of the common one with a look of its own, and no other copy knows its number. So whoever is shown to others is sent with the records of what he wears and holds */
static BYTE *ItemsOf(DWORD id) { return PTRAT(GAME(id & 0x80000000 ? 0x4EF930 : id & 0x40000000 ? 0x4EF940 : 0x4EF920), 0); }

int ItemRead(DWORD id, const BYTE **data, DWORD *size, DWORD *flags)
{
    BYTE *base = ItemsOf(id), *entry;
    int i = base ? ((int (*)(BYTE *, DWORD))GAME(0x104660))(base, id & 0x3FFFFFFF) : -1;
    if (i < 0)
        return 0;
    entry = PTRAT(base, 0x10) + (size_t)i * 16;
    *flags = U32AT(entry, 4);
    *size = U32AT(entry, 0xC);
    *data = PTRAT(base, 0x18) + U32AT(entry, 8);
    return *size > 0 && *size <= MOST_ITEM;
}

/* a record of a thing is a row of parts, each with its size: the game walks along them and would walk for ever over one without any */
int ItemWhole(const BYTE *data, DWORD size)
{
    DWORD at = 0, part;
    while (at + 8 <= size)
    {
        memcpy(&part, data + at + 4, 4);
        if (part < 8 || part > size - at)
            return 0;
        at += part;
    }
    return at == size;
}

/* a record of another copy's thing among those of this save; its number here */
DWORD ItemAdd(const BYTE *data, DWORD size, DWORD flags)
{
    struct { const BYTE *data; DWORD size, room, flags, rest; } blob = {data, size, size, 0x38, 0};
    BYTE *base = PTRAT(GAME(0x4EF930), 0);
    DWORD id = ((DWORD (*)(BYTE *))GAME(0x104580))(base), at = 0xFFFFFFFF;
    ((char (*)(BYTE *, DWORD, DWORD *))GAME(0x1046F0))(base, id, &at);
    if (at == 0xFFFFFFFF)
        return 0;
    U32AT(PTRAT(base, 0x10), (size_t)at * 16 + 4) = flags;
    ((void (*)(BYTE *, DWORD, void *))GAME(0x1048E0))(base, at, &blob);
    return id | U32AT(base, 0x30);
}

/* the numbers of what a character holds and wears, in their places of the record */
static int Carried(BYTE *record, DWORD **places, int most)
{
    int n = 0, i, worn = (int)U32AT(record, 0x84);
    /* the two hands, then what the hands had before: a number and marks each */
    for (i = 0; i < 4 && n < most; i++)
        places[n++] = (DWORD *)(record + 0x64 + i * 8);
    for (i = 0; i < worn && i < 32 && n < most; i++)
        places[n++] = (DWORD *)(PTRAT(record, 0x88) + i * 8);
    return n;
}

/* what another copy needs to make this character: his record as the game's files have it (without his bag), then the things only this save knows:
   u32 size, the record, u32 how many, each — u32 number, u32 flags, u32 size, its record. The main thread; the caller frees it */
static BYTE *LookOf(BYTE *record, int *size)
{
    Stream s;
    BYTE *out, *p;
    DWORD *places[MOST_CARRIED], bag = U32AT(record, 0xF0), left, things = 0;
    int n = Carried(record, places, MOST_CARRIED), i;
    memset(&s, 0, sizeof s);
    ((void (*)(void *, __int64))GAME(0xED70))(&s.data, 0x4000);
    s.room = 0x4000;
    s.flags = 0x38;
    s.at = s.data;
    U32AT(record, 0xF0) = 0;
    ((void (*)(BYTE *, Stream *))GAME(0x1140A0))(record, &s);
    U32AT(record, 0xF0) = bag;
    left = (DWORD)(s.at - s.data);
    out = p = left > 0 && left <= MOST_RECORD ? (BYTE *)malloc(MOST_LOOK) : NULL;
    if (out)
    {
        BYTE *count;
        memcpy(p, &left, 4);
        memcpy(p + 4, s.data, left);
        count = p += 4 + left;
        p += 4;
        for (i = 0; i < n; i++)
        {
            const BYTE *data;
            DWORD id = *places[i], bytes, flags;
            if (!(id & 0xC0000000) || !ItemRead(id, &data, &bytes, &flags) || (p - out) + 12 + bytes > MOST_LOOK)
                continue;
            memcpy(p, &id, 4);
            memcpy(p + 4, &flags, 4);
            memcpy(p + 8, &bytes, 4);
            memcpy(p + 12, data, bytes);
            p += 12 + bytes;
            things++;
        }
        memcpy(count, &things, 4);
        *size = (int)(p - out);
    }
    ((void (*)(void *))GAME(0xEDD0))(s.data);
    return out;
}

/* the other way: a record of the game's made into him who has come. 0 — it is not whole */
static int LookInto(const BYTE *look, int size, BYTE *record)
{
    DWORD *places[MOST_CARRIED], bytes, things, k;
    const BYTE *p = look, *end = look + size;
    Stream s;
    int n, i;
    if (size < 8 || (memcpy(&bytes, p, 4), bytes < 144) || bytes > MOST_RECORD || p + 4 + bytes + 4 > end)
        return 0;
    /* what the reader takes on trust: that it is a character, as long as it says, and how many things he wears (FUN_1001140a0 writes them there) */
    memcpy(&things, p + 4, 4);
    memcpy(&k, p + 8, 4);
    if (things != 0xCDAC07 || k != bytes - 8 || (memcpy(&k, p + 4 + 132, 4), k > 32) || 136 + k * 8 > bytes)
        return 0;
    U32AT(record, 0x188) = 0;
    PTRAT(record, 0x190) = NULL;
    memset(record + 0x198, 0, 0x28);
    memset(&s, 0, sizeof s);
    s.data = s.at = (BYTE *)p + 4;
    s.size = s.room = bytes;
    s.flags = 0x38;
    if (!((char (*)(BYTE *, Stream *))GAME(0x115450))(record, &s))
        return 0;
    p += 4 + bytes;
    memcpy(&things, p, 4);
    p += 4;
    n = Carried(record, places, MOST_CARRIED);
    for (k = 0; k < things && k < MOST_CARRIED && p + 12 <= end; k++)
    {
        DWORD id, flags, here;
        memcpy(&id, p, 4);
        memcpy(&flags, p + 4, 4);
        memcpy(&bytes, p + 8, 4);
        p += 12;
        if (bytes > MOST_ITEM || p + bytes > end || !ItemWhole(p, bytes))
            return 0;
        here = ItemAdd(p, bytes, flags);
        p += bytes;
        for (i = 0; i < n; i++)
            if (*places[i] == id)
                *places[i] = here | 0x20000000;     /* (so that a number put in is not taken for one still to be changed) */
    }
    for (i = 0; i < n; i++)
        if (*places[i] & 0x20000000)
            *places[i] &= ~0x20000000u;
        else if (*places[i] & 0xC0000000)
            *places[i] = 0;                         /* nobody has told what it is */
    return 1;
}

static char Make(void *data)
{
    Puppet *p = (Puppet *)data;
    if (p->used && g_scene && !WorkerIdle())
    {
        Later(Make, p);
        return 0;
    }
    __try
    {
        BYTE *player = PTRAT(GAME(PLAYER), 0), *scene = player ? SceneOf(player) : NULL, *wish, *record;
        const Shot *shot = Newest(p);
        int k;
        if (!p->used || p->record || !scene || !shot || !p->look)
            return 0;
        /* a character of the game's list for the wish; what he is comes from the other game */
        wish = ((BYTE * (*)(const char *)) GAME(0x132430))(GameString("opponent01", 10));
        record = wish ? PTRAT(wish, 0) : NULL;
        if (!record)
        {
            Log("net no wish");
            return 0;
        }
        if (!LookInto(p->look, p->look_size, record))
        {
            /* nobody knows who that is: he is not made (what the wish has taken stays with the game: it is small, and this is not to happen among friends) */
            Log("net look not read");
            free(p->look);
            p->look = NULL;
            p->leaving = 1;
            return 0;
        }
        ((void (*)(void *, DWORD, BYTE *))GAME(0x1B9FA0))(PTRAT(GAME(ACTORS), 0), 0, record);
        for (k = 0; k < 3; k++)
            F32AT(wish, 0xC + k * 4) = shot->place[k] + p->shift[k] + shot->feet[k];
        /* one who takes another's place is not made inside of him: they would throw each other away */
        if (p >= &g_puppets[COMING] && p < &g_puppets[CREATURES] && g_puppets[p - &g_puppets[COMING]].used)
            F32AT(wish, 0x10) += 2000;
        F32AT(wish, 0x18) = shot->yaw;
        PTRAT(wish, 0x64) = NULL;       /* the things of the one the wish was for; ours are among those of the save */
        PTRAT(wish, 0x5C) = ((BYTE * (*)(void *, float *)) PTRAT(scene, 0x1D10))(PTRAT(scene, 0x1D18), (float *)(wish + 0xC));
        U32AT(wish, 0x6C) = 0x2500;     /* (0x2000 — he is not written into the game's save, as a demon that has been called) */
        U32AT(record, 0x5C) = *(DWORD *)GAME(LOCALE);
        p->record = record;
        (*(void (**)(BYTE *))GAME(CREATE))(wish);
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("net fault make");
    }
    return 0;
}

/* from now on this character is led; 0 — he is not whole yet */
static int LeadHim(Puppet *p, BYTE *who)
{
    int n = who ? (int)U32AT(who, 0x910) : 0, i, k;
    if (!who || n < 2 || n > PARTS || (p->record && !who[0x4C8] && U32AT(who, 0xDF4) != 0xA00))
        return 0;
    memset(p->of_bone, -1, sizeof p->of_bone);
    for (i = 0; i < n; i++)
    {
        BYTE *part = PTRAT(PTRAT(who, 0x918), i * 8), *up = PTRAT(part, 0x428);
        DWORD b = U32AT(part, 0x468);
        p->part[i] = part;
        p->parent[i] = -1;
        for (k = 0; k < i; k++)
            if (p->part[k] == up)
                p->parent[i] = k;
        if ((i > 0 && p->parent[i] < 0) || b >= 64)
            return 0;
        p->of_bone[b] = (signed char)i;
        p->weight[i] = F32AT(part, 0x54);
    }
    p->light = p->posture = 0;
    p->parts = n;
    p->last = SIM_NOW();
    p->posed = 0;
    p->fresh = 4;
    p->who = who;
    Thin(p, 1);
    Remember();
    return 1;
}

/* a body is taken away only when nobody touches it: the world counts the touches of the step before, and one that is gone by then would be read out of memory that is no more (SEEN:
   an error of the game's steps). So at first it touches nothing, and some steps later it goes */
static void Leave(Puppet *p)
{
    if (!p->who)
        p->leaving = 1;
    else if (!p->leaving)
    {
        p->leaving = 4;
        p->id |= 0x20000000;        /* (nobody is to find him by his number any more) */
        Thin(p, 1);
    }
}

static void Lead(Puppet *p)
{
    BYTE *who = p->record ? PersonOf(g_scene, p->record) : NULL;
    if (who && LeadHim(p, who))
    {
        Log("net body %X is here", p->id);
        if (p->creature)
            WireSay(0, SAY_HOLDS, &p->id, 4);
    }
}

/* one made anew takes the place of the one before him: at the same step, so that he is never away */
static void Changes(int place)
{
    Puppet *old = &g_puppets[place], *p = &g_puppets[COMING + place];
    if (!p->used || !p->who || !p->posed || p->leaving || p->fresh > 0)
        return;
    if (old->used)
    {
        static Puppet other;
        other = *old;
        *old = *p;
        *p = other;
        Leave(p);
    }
    else
    {
        *old = *p;
        memset(p, 0, sizeof *p);
    }
    old->fresh = 1;         /* from the next step on he is solid */
    Remember();
}

static void Forget(Puppet *p)
{
    BYTE *was = p->who;
    free(p->look);
    memset(p, 0, sizeof *p);
    if (was)
        Remember();
}

/* a character made for another copy's leaves records behind: his own in the base of characters, those of his things in the level's. They are of no use when he has gone, and would go into
   every save */
typedef struct { DWORD id; int count; DWORD things[MOST_CARRIED]; } Traces;

static void TracesOf(BYTE *record, Traces *t)
{
    DWORD *places[MOST_CARRIED];
    int n = Carried(record, places, MOST_CARRIED), i;
    t->id = U32AT(record, 0x124);
    t->count = 0;
    for (i = 0; i < n; i++)
        if (*places[i] & 0xC0000000)
            t->things[t->count++] = *places[i];
}

/* the main thread, with the worker idle */
static void Erase(const Traces *t)
{
    int i, k;
    for (i = 0; i < t->count; i++)
    {
        for (k = 0; k < i && t->things[k] != t->things[i]; k++)
            ;
        if (k == i)
            ((void (*)(DWORD))GAME(0x102520))(t->things[i]);
    }
    if (t->id & 0x40000000)
        ((void (*)(void *, DWORD))GAME(0x1BA430))(PTRAT(GAME(ACTORS), 0), t->id & 0xFFFFFFF);
}

static char Erased(void *data)
{
    if (!WorkerIdle())
    {
        Later(Erased, data);
        return 0;
    }
    __try
    {
        Erase((Traces *)data);
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("net fault erase");
    }
    free(data);
    return 0;
}

/* 1 — the record of a thing some character made here for another copy wears or holds: it goes when he goes, and nothing else is to have its number */
int NetOwns(DWORD number)
{
    DWORD *places[MOST_CARRIED];
    int i, k, n;
    for (i = 0; i < MAX_PUPPETS; i++)
        if (g_puppets[i].used && g_puppets[i].record)
            for (n = Carried(g_puppets[i].record, places, MOST_CARRIED), k = 0; k < n; k++)
                if (*places[k] == number)
                    return 1;
    return 0;
}

/* out of the level, as the game takes away one who has got out of its grid (FUN_1000ac2a0) */
static void TakeAway(Puppet *p)
{
    BYTE *who = p->who;
    if (who && !(U32AT(who, 8) & 0x80000))
    {
        Traces *t = p->record ? (Traces *)malloc(sizeof *t) : NULL;
        if (t)
        {
            TracesOf(p->record, t);
            Later(Erased, t);
        }
        if (PTRAT(who, 0xD40))
            ((void (*)(BYTE *))GAME(0xAF590))(PTRAT(who, 0xD40));
        U32AT(who, 8) |= 0x80000;
        ((void (*)(BYTE *, BYTE *, int))GAME(0x5BED0))(PTRAT(who, 0x1000), PTRAT(who, 0x18), 1);
        Log("net body %X goes", p->id);
    }
    Forget(p);
}

/* the host is gone: his creatures think for themselves again */
static void Free(Puppet *p)
{
    BYTE *who = p->who;
    if (who)
    {
        who[0x1318] = 0;
        Thin(p, 0);
        if (Alive(who))
        {
            /* from the pose he is in, as the game takes one who rises (eck_motions.c does the same at the end of a clip) */
            U32AT(who, 0xDF4) = U32AT(who, 0xDF4) & 0x200 ? 0x200 : 0;
            U32AT(who, 0x970) = 0;
            ((void (*)(BYTE *))GAME(0x179DE0))(who);
            ((void (*)(BYTE *))GAME(0x1794F0))(who);
        }
    }
    Forget(p);
}

/* ------------------------------------------------------------------ the mirror: a try of all of it in one game (a line «mirror x z delay») */

static struct
{
    int on, every;
    float x, z;
    int delay;
    BYTE *who;
} g_mirror;

static char MirrorLook(void *data)
{
    Puppet *p = (Puppet *)data;
    BYTE *player = PTRAT(GAME(PLAYER), 0);
    if (p->used && player && !p->look)
    {
        p->look = LookOf(PTRAT(player, 0x10A0), &p->look_size);
        Log("net look %d bytes", p->look_size);
        if (p->look)
            Make(p);
    }
    return 0;
}

static void Mirror(BYTE *player)
{
    static int step;
    Puppet *p = &g_puppets[0];
    BYTE bytes[SHOT_MOST];
    static Shot s, got;
    int n;
    if (++step % g_mirror.every || !ReadBody(player, &s))
        return;
    n = Pack(&s, bytes);
    if (Unpack(bytes, n, &got) != n)
    {
        Log("net shot %d is not itself", n);
        return;
    }
    if (!p->used)
    {
        memset(p, 0, sizeof *p);
        p->id = 1;
        p->delay = g_mirror.delay;
        p->shift[0] = g_mirror.x;
        p->shift[2] = g_mirror.z;
        p->used = 1;
        p->asked = SIM_NOW();
        Take(p, &got);
        Later(MirrorLook, p);
        return;
    }
    Take(p, &got);
}

/* ------------------------------------------------------------------ the players */

/* the others, by their places */
static struct
{
    BYTE *look;
    int look_size, locale, gate, changed, seen; /* seen — a snapshot of him has come since this copy is in the level */
    int shots;
    DWORD told;
} g_others[MAX_PLAYERS];

/* everybody begins a level at one place: whoever is not the host steps aside before the others see him. Till then he says nothing of himself */
static DWORD g_arrived;
static int g_settled;

static struct
{
    int on, port, most, host, every, delay, tell;     /* a snapshot once in so many steps; it is shown so many milliseconds later */
    char at[128], name[NAME];
    DWORD content;
} g_game = {0, 0, MAX_PLAYERS, 0, 3, 90, 0};
static DWORD g_told;

/* ------------------------------------------------------------------ words for the player: lines «say» of the file, in the letters of the game's font */

enum { TOLD_CAME, TOLD_GONE, TOLD_LOST, TOLD_CONTENT, TOLD_VERSION, TOLD_FELL, TOLD_WAIT, TOLD_AWAY, TOLD_COUNT };
static const char *const ToldNames[TOLD_COUNT] = {"came", "gone", "lost", "content", "version", "fell", "wait", "away"};
static char g_told_text[2][TOLD_COUNT][160];    /* in Russian, in English */

static void SayLine(const char *line, int english)
{
    int i;
    for (i = 0; i < TOLD_COUNT; i++)
    {
        size_t n = strlen(ToldNames[i]);
        if (!strncmp(line, ToldNames[i], n) && line[n] == ' ')
            strncpy_s(g_told_text[english][i], sizeof g_told_text[0][0], line + n + 1, _TRUNCATE);
    }
}

static char TellIt(void *data)
{
    __try
    {
        /* the game keeps the line as long as it shows it, and never frees it: so do we */
        ((void (*)(const char *, int))GAME(0x1C2D60))(GameString((char *)data, (int)strlen((char *)data)), 0);
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("net fault words");
    }
    free(data);
    return 0;
}

/* «%» of a line is the name */
static void SayTo(int what, const char *name)
{
    const char *t = g_told_text[WordsEnglish() ? 1 : 0][what][0] ? g_told_text[WordsEnglish() ? 1 : 0][what] : g_told_text[0][what];
    const char *at = strchr(t, '%');
    char *all = t[0] && g_scene && *(volatile DWORD *)GAME(IN_LEVEL) == 3 ? (char *)malloc(256) : NULL;
    if (!all)
        return;
    if (at)
        _snprintf_s(all, 256, _TRUNCATE, "%.*s%s%s", (int)(at - t), t, name, at + 1);
    else
        strcpy_s(all, 256, t);
    Later(TellIt, all);
}

static DWORD g_look_asked, g_look_sign;     /* of the look the others have */
static volatile LONG g_look_again;          /* somebody has come who has not seen it */

DWORD Hash(DWORD h, const void *data, size_t n)
{
    const BYTE *p = (const BYTE *)data;
    while (n--)
        h = (h ^ *p++) * 16777619u;
    return h;
}

/* what of a record is seen: name, build (as far as an eye tells), face and colours, race, what he holds and wears */
static DWORD LookSign(BYTE *record)
{
    DWORD h = Hash(2166136261u, record + 0xC, 0x20);
    int build[2], i, worn = (int)U32AT(record, 0x84);
    /* (a body that grows changes a little all the time: only a step an eye sees is told) */
    build[0] = (int)floorf(F32AT(record, 0x2C) * 12 + 0.5f);
    build[1] = (int)floorf(F32AT(record, 0x30) * 12 + 0.5f);
    h = Hash(h, build, 8);
    h = Hash(h, record + 0x34, 0x24);
    for (i = 0; i < 2; i++)
        h = Hash(h, record + 0x64 + i * 8, 4);
    for (i = 0; i < worn && i < 32; i++)
        h = Hash(h, PTRAT(record, 0x88) + i * 8, 4);
    return h;
}

/* the main thread: the others are told what the player's character looks like when it is another than they know */
static char TellLook(void *data)
{
    (void)data;
    __try
    {
        BYTE *player = PTRAT(GAME(POSSESSED), 0) ? PTRAT(GAME(POSSESSED), 0) : PTRAT(GAME(PLAYER), 0), *record = player ? PTRAT(player, 0x10A0) : NULL, *look;
        DWORD sign = record ? LookSign(record) : 0;
        int size = 0;
        if (!record || (sign == g_look_sign && !InterlockedExchange(&g_look_again, 0)))
            return 0;
        look = LookOf(record, &size);
        if (look)
        {
            WireSay(WIRE_ALL, SAY_LOOK, look, size);
            if (g_game.tell > 2)
            {
                FILE *f;
                if (!fopen_s(&f, "Userdata\\eck_look.bin", "wb") && f)
                {
                    fwrite(look, 1, size, f);
                    fclose(f);
                }
            }
            g_look_sign = sign;
            Log("net look sent %d", size);
            free(look);
        }
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("net fault look");
    }
    return 0;
}

/* the body that is his own: while he is in another's, that one stands */
static BYTE *Mine(void)
{
    BYTE *own = PTRAT(GAME(POSSESSED), 0);
    return own ? own : PTRAT(GAME(PLAYER), 0);
}

static DWORD NumberOf(const BYTE *who) { return U32AT(PTRAT(who, 0x10A0), 0x124); }

/* ------------------------------------------------------------------ blows */

/* a blow of this player that has met a body another game counts: as the game itself writes down what its weapons meet (+0xC18 …). The owner's game counts it: the wound, the push, the voice */
typedef struct
{
    DWORD id;                       /* whom: a player's place, a creature's number */
    BYTE of, kind, bone, blade;     /* OF_…; a body, a weapon, a shield (+0xC18: 1, 2, 3); the part of him — from 0x80 on, a thing in his hands; which of the weapons */
    BYTE first, blow, slot, rest;
    DWORD marks;                    /* +0x1018 */
    float phase, power, at[3], on[3], way[4];   /* where: in the part of him, along the weapon; the way of the weapon and its square */
} Blow;

static void Inside(const BYTE *body, const float world[3], float out[3])
{
    const float *m = (const float *)(body + 0x2A0);
    float v[3];
    int i;
    for (i = 0; i < 3; i++)
        v[i] = world[i] - m[9 + i];
    for (i = 0; i < 3; i++)
        out[i] = v[0] * m[i * 3] + v[1] * m[i * 3 + 1] + v[2] * m[i * 3 + 2];
}

static void Outside(const BYTE *body, const float in[3], float out[3])
{
    const float *m = (const float *)(body + 0x2A0);
    int i;
    Turned(in, m, out);
    for (i = 0; i < 3; i++)
        out[i] += m[9 + i];
}

static BYTE *PartOf(BYTE *who, int bone)
{
    int n = (int)U32AT(who, 0x910), i;
    if (bone >= 0x80)
    {
        BYTE *t = bone - 0x80 < THINGS ? PTRAT(who, Held[bone - 0x80]) : NULL;
        return t;
    }
    for (i = 0; i < n && i < PARTS; i++)
        if ((int)U32AT(PTRAT(PTRAT(who, 0x918), i * 8), 0x468) == bone)
            return PTRAT(PTRAT(who, 0x918), i * 8);
    return NULL;
}

/* the game's own place for a blow another is to count (0x4F0900): it plays the sound, throws the weapon back, and gives the wound here instead of taking it from him. Blood is only
   seen, so it flows at once */
typedef struct { BYTE *who, *him; DWORD part; float cut, blunt, stagger, at[3], way[3]; } GameBlow;

static void Counted(GameBlow *b)
{
    BYTE *splash = PTRAT(GAME(0x4F0860), 0), *part = PTRAT(b->who, 0xC20);
    float way[3], n;
    int i;
    if (!splash || !(U32AT(b->him, 0x10A8) & 1) || !(b->cut > 0.05f) || U32AT(b->who, 0xC18) != 1)
        return;
    memcpy(way, b->who + 0x948, 12);
    n = sqrtf(way[0] * way[0] + way[1] * way[1] + way[2] * way[2]);
    if (n < 1e-4f)
        return;
    for (i = 0; i < 3; i++)
        way[i] /= n;
    ((void (*)(BYTE *, float *, float *, float, BYTE *))GAME(0x1000E0))(splash, (float *)(b->who + 0xC28), way, b->cut < 1.67f ? b->cut * 120 : 200, part);
}

static void Harmless(BYTE *who, BYTE *him)
{
    float keep[3];
    memcpy(keep, him + 0xD58, 12);
    PTRAT(GAME(0x4F0900), 0) = (BYTE *)Counted;
    ((void (*)(BYTE *))GAME(0x159A60))(who);
    PTRAT(GAME(0x4F0900), 0) = NULL;
    memcpy(him + 0xD58, keep, 12);
    U32AT(who, 0xC18) = 0;
}

static void TellBlow(BYTE *who, BYTE *him, BYTE *part, const Puppet *v)
{
    BYTE *blade = PTRAT(who, 0xC38);
    int bone = (int)U32AT(part, 0x468), i;
    Blow m;
    memset(&m, 0, sizeof m);
    m.id = v->creature ? v->id : v->id - 1;
    m.of = v->creature ? OF_CREATURE : OF_PLAYER;
    m.kind = (BYTE)U32AT(who, 0xC18);
    if (bone < 0)
    {
        BYTE *up = part;
        int depth = 0;
        /* (the head of a flail hangs on its handle) */
        for (i = 0; i < THINGS && bone < 0; i++)
            for (up = part, depth = 0; up && depth < 6 && bone < 0; up = PTRAT(up, 0x428), depth++)
                if (up == PTRAT(him, Held[i]))
                    bone = 0x80 + i;
        if (bone < 0)
            return;
    }
    m.bone = (BYTE)bone;
    for (i = 0; i < BLADES; i++)
        if (PTRAT(who, 0x978 + i * 8) == blade)
            m.blade = (BYTE)i;
    m.first = PTRAT(who, 0x988) == PTRAT(who, 0x930) && U32AT(who, 0x920) > 1;
    m.blow = (BYTE)U32AT(who, 0x1068);
    m.slot = (BYTE)U32AT(who, 0x9B8);
    m.marks = U32AT(who, 0x1018);
    m.phase = F32AT(who, 0xA28);
    m.power = F32AT(who, 0x129C);
    Inside(part, (float *)(who + 0xC28), m.at);
    Inside(blade, (float *)(who + 0xC28), m.on);
    memcpy(m.way, who + 0x948 + m.blade * 16, 16);
    WireSay(v->creature ? 0 : (int)v->id - 1, SAY_BLOW, &m, sizeof m);
}

/* the game is about to count what a weapon of his has met. 1 — it is not for this game, or done */
int NetBlow(BYTE *who)
{
    BYTE *part, *him;
    Puppet *a, *v;
    if (!g_led)
        return 0;
    part = PTRAT(who, 0xC20);
    him = part ? PTRAT(part, 0x420) : NULL;
    if (!him || !PTRAT(who, 0xC38) || (U32AT(him, 0xC) & 0xFF000000) != 0x1A000000)
        return 0;
    a = PuppetOf(who);
    v = PuppetOf(him);
    if (!a && !v)
        return 0;
    if (a && a->creature && !v)
        return 0;           /* a creature of the host strikes this player: it is counted here, where he has seen it */
    if (!a && v && who == Mine())
        TellBlow(who, him, part, v);
    Harmless(who, him);
    return 1;
}

/* after it: what has met somebody wounds no more in this blow */
void NetBlowDone(BYTE *who)
{
    Puppet *a = g_led ? PuppetOf(who) : NULL;
    int i;
    if (!a || !a->heated)
        return;
    for (i = 0; i < BLADES; i++)
        if (a->heated & 1 << i)
        {
            BYTE *blade = PTRAT(who, 0x978 + i * 8);
            if (blade && !(U32AT(blade, 0xC) & HOT))
                a->spent |= (BYTE)(1 << i);
        }
}

int Sane(const float *v, int n, float most)
{
    while (n--)
        if (!(fabsf(v[n]) <= most))
            return 0;
    return 1;
}

/* another player's blow has met somebody this game counts: his body here is given what the game writes down of a blow, and the game counts it as its own */
static void Struck(int from, const Blow *m)
{
    Puppet *a = &g_puppets[from];
    BYTE *who = a->used ? a->who : NULL, *him, *part, *blade, *held;
    BYTE keep[0x48], met[0x28];
    float place[3], world[3], was, turned[3];
    DWORD slot, blow, marks;
    Shield shield;
    float phase, power;
    int i;
    him = m->of == OF_PLAYER ? ((int)m->id == WireMe() ? Mine() : NULL) : g_game.host ? PersonById(g_scene, m->id) : NULL;
    if (!who || !him || m->kind < 1 || m->kind > 3 || m->blade >= BLADES || m->first >= BLADES || !Sane(m->at, 3, 400) || !Sane(m->on, 3, 400) || !Sane(m->way, 4, 1100) ||
        !Sane(&m->phase, 1, 4) || !Sane(&m->power, 1, 8) || PuppetOf(him))
        return;
    part = PartOf(him, m->bone);
    held = m->first < (int)U32AT(who, 0x920) ? PTRAT(who, 0x928 + m->first * 8) : NULL;
    blade = BladeOf(who, m->blade);
    if (!part || !held || !blade)
    {
        Log("net blow of %d met nothing here: bone %X", from, m->bone);
        return;
    }
    was = Health(him);
    memcpy(keep, who + 0x948, sizeof keep);
    memcpy(met, who + 0xC18, sizeof met);
    memcpy(place, blade + 0x2C4, 12);
    slot = U32AT(who, 0x9B8);
    blow = U32AT(who, 0x1068);
    marks = U32AT(who, 0x1018);
    phase = F32AT(who, 0xA28);
    power = F32AT(who, 0x129C);
    Outside(part, m->at, world);
    /* the weapon stands where it met him in the other game: the same place along it */
    Turned(m->on, (float *)(blade + 0x2A0), turned);
    for (i = 0; i < 3; i++)
        F32AT(blade, 0x2C4 + i * 4) = world[i] - turned[i];
    U32AT(who, 0x970) = 1;
    PTRAT(who, 0x978) = blade;
    PTRAT(who, 0x988) = held;
    memcpy(who + 0x948, m->way, 16);
    U32AT(who, 0x9B8) = m->slot;
    U32AT(who, 0x1068) = m->blow;
    U32AT(who, 0x1018) = m->marks & ~0x1240u;       /* (its marks of what has been played and met are of the other game) */
    F32AT(who, 0xA28) = m->phase;
    F32AT(who, 0x129C) = m->power;
    U32AT(who, 0xC18) = m->kind;
    PTRAT(who, 0xC20) = part;
    memcpy(who + 0xC28, world, 12);
    PTRAT(who, 0xC38) = blade;
    ShieldUp(who, &shield);
    ((void (*)(BYTE *))GAME(0x159A60))(who);
    ShieldDown(&shield);
    memcpy(who + 0x948, keep, sizeof keep);
    memcpy(who + 0xC18, met, sizeof met);
    U32AT(who, 0xC18) = 0;
    memcpy(blade + 0x2C4, place, 12);
    U32AT(who, 0x9B8) = slot;
    U32AT(who, 0x1068) = blow;
    U32AT(who, 0x1018) = marks;
    F32AT(who, 0xA28) = phase;
    F32AT(who, 0x129C) = power;
    Log("net blow of %d kind %d bone %X: %.3f -> %.3f", from, m->kind, m->bone, was, Health(him));
}

/* ------------------------------------------------------------------ sounds */

typedef void (*SoundAtFn)(void *mixer, int *set, const float *at, float loud, float pitch, DWORD marks);
typedef void (*SoundKeptFn)(void *mixer, int *set, const float *at, float loud, float pitch, void **channel);
typedef void (*SoundTwoFn)(int *set, const float *at, float loud, float pitch, void *channel);
static SoundAtFn g_sound_at;
static SoundKeptFn g_sound_kept;
static SoundTwoFn g_sound_two;

/* whose voice it is: the game gives the place of it by a pointer into the one who makes it (+0xAB4); NULL — it is not a character's */
static BYTE *Whose(const float *at)
{
    BYTE *who = (BYTE *)at - 0xAB4;
    __try
    {
        if (PTRAT(who, 0) == GAME(0x31B4C8) && PTRAT(who, 0x10A0))
            return who;
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
    }
    return NULL;
}

/* the steps and the falls of a body that is led sound by themselves: its feet do touch the floor here. A cry, a breath, the swish of a blow are his own game's word */
typedef struct { DWORD id; BYTE of, rest; WORD set; float loud, pitch; } Sound;

/* 1 — it is not to sound here */
static int Noise(int *set, const float *at, float loud, float pitch)
{
    BYTE *who = g_game.on && set && WireMe() >= 0 ? Whose(at) : NULL;
    Sound m;
    if (!who)
        return 0;
    if (g_led && PuppetOf(who))
        return 1;
    memset(&m, 0, sizeof m);
    if (who == Mine())
    {
        m.of = OF_PLAYER;
        m.id = (DWORD)WireMe();
    }
    else if (g_game.host)
    {
        m.of = OF_CREATURE;
        m.id = NumberOf(who);
    }
    else
        return 0;
    m.set = (WORD)set[0x14];
    m.loud = loud;
    m.pitch = pitch;
    WireSay(WIRE_ALL, SAY_SOUND, &m, sizeof m);
    return 0;
}

/* a set of sounds by the place of its first in the game's package: the package is the same in every copy */
static int *SetOf(int entry)
{
    int n = *(int *)GAME(0x4EED90), i;
    BYTE *list = PTRAT(GAME(0x4EEDA0), 0), *package = PTRAT(GAME(0x4EEBE0), 0);
    char name[20];
    for (i = 0; list && i < n; i++)
    {
        int *set = (int *)PTRAT(list, i * 8);
        if (set && set[0x14] == entry)
            return set;
    }
    if (!package || entry < 0 || entry >= (int)U32AT(package, 8))
        return NULL;
    memcpy(name, PTRAT(package, 0x10) + entry * 0x20, 16);
    name[16] = 0;
    n = (int)strlen(name);
    return n > 2 ? ((int *(*)(const char *))GAME(0xCCB60))(GameString(name, n - 2)) : NULL;
}

static Puppet *CreatureOf(DWORD id);

static void Sounds(int from, const Sound *m)
{
    Puppet *p = m->of == OF_PLAYER ? &g_puppets[from] : from == 0 ? CreatureOf(m->id) : NULL;
    void *mixer = PTRAT(GAME(0x4EEBD0), 0);
    int *set;
    if (!p || !p->used || !p->who || !mixer || !g_sound_at || !Sane(&m->loud, 2, 20))
        return;
    set = SetOf(m->set);
    if (set && set[0] > 0)
        g_sound_at(mixer, set, (float *)(p->who + 0xAB4), m->loud, m->pitch, 0);
    if (g_game.tell > 1)
        Log("net sound %d of %X loud %.2f %s", m->set, p->id, m->loud, set && set[0] > 0 ? "plays" : "is not here");
}

static void OnSoundKept(void *mixer, int *set, const float *at, float loud, float pitch, void **channel)
{
    if (!Noise(set, at, loud, pitch))
        g_sound_kept(mixer, set, at, loud, pitch, channel);
}

static void OnSoundTwo(int *set, const float *at, float loud, float pitch, void *channel)
{
    if (!Noise(set, at, loud, pitch))
        g_sound_two(set, at, loud, pitch, channel);
}

static void SoundsBegin(void)
{
    g_sound_at = (SoundAtFn)GAME(0xCD390);
    g_sound_kept = (SoundKeptFn)Detour(0xCD1D0, 9, (void *)OnSoundKept);
    g_sound_two = (SoundTwoFn)Detour(0xCCF60, 9, (void *)OnSoundTwo);
    if (!g_sound_kept || !g_sound_two)
        Log("net sounds off");
}

/* ------------------------------------------------------------------ what abilities do to a body another game counts */

typedef struct { DWORD id; BYTE of, op, rest[2]; float n[6]; char text[1]; } Deed;

int NetPosture(BYTE *who)
{
    Puppet *p = g_led ? PuppetOf(who) : NULL;
    return p ? p->posture : 0;
}

/* 1 — it is told to his game */
int NetStep(BYTE *on, int op, const float *n, const char *text)
{
    Puppet *v = g_led && g_game.on ? PuppetOf(on) : NULL;
    int size = text ? (int)strlen(text) : 0;
    BYTE bytes[600];
    Deed *d = (Deed *)bytes;
    if (!v || size > 500)
        return 0;
    memset(d, 0, sizeof *d);
    d->id = v->creature ? v->id : v->id - 1;
    d->of = v->creature ? OF_CREATURE : OF_PLAYER;
    d->op = (BYTE)op;
    memcpy(d->n, n, sizeof d->n);
    memcpy(d->text, text ? text : "", size + 1);
    WireSay(v->creature ? 0 : (int)v->id - 1, SAY_STEP, d, (int)(d->text - (char *)d) + size + 1);
    return 1;
}

static void Done(int from, const Deed *d, int size)
{
    Puppet *a = &g_puppets[from];
    BYTE *who = a->used ? a->who : NULL;
    BYTE *him = d->of == OF_PLAYER ? ((int)d->id == WireMe() ? Mine() : NULL) : g_game.host ? PersonById(g_scene, d->id) : NULL;
    if (size < (int)(d->text - (char *)d) + 1 || !who || !him || PuppetOf(him) || !Sane(d->n, 6, 1e6f))
        return;
    /* (a message ends with a zero of its own) */
    StepFrom(who, him, d->op, d->n, d->text);
}

/* the pace of the time (eck_time.c): what one of those who play together has asked for, the game of everybody does */
typedef struct { int keys, slow, ms; } Tempo;
static int g_tempo_of = -1;             /* whose the keys' pace is */

static void TellTime(int to, int keys, int slow, int ms)
{
    Tempo t;
    t.keys = keys;
    t.slow = slow;
    t.ms = ms;
    WireSay(to, SAY_TIME, &t, sizeof t);
}

void NetTime(int keys, int slow, int ms)
{
    if (g_game.on && WireMe() >= 0)
        TellTime(WIRE_ALL, keys, slow, ms);
}

/* the sky over the level (eck_sky.c): what has changed it in one game, changes it in all of them */
typedef struct { Sky sky; int what; DWORD ms; } SkyWord;

void NetSky(int to, const Sky *sky, int what, DWORD ms)
{
    SkyWord w;
    if (!g_game.on || WireMe() < 0)
        return;
    w.sky = *sky;
    w.what = what;
    w.ms = ms;
    WireSay(to < 0 ? WIRE_ALL : to, SAY_SKY, &w, sizeof w);
}

static void SkyCame(const Message *m)
{
    SkyWord w;
    if (m->size != sizeof w)
        return;
    memcpy(&w, m->data, sizeof w);
    if (Sane(&w.sky.time, 7, 1e6f) && w.sky.fog >= 3 && w.sky.fog <= 1000 && w.sky.time >= 0 && w.sky.time <= 1 && w.sky.clouds >= 0 && w.sky.clouds <= 1 && w.sky.rain >= 0 && w.sky.rain <= 1 &&
        w.sky.wind >= 0 && w.sky.wind <= 1 && w.ms <= 3600000)
        SkyTo(&w.sky, w.what & (SKY_TIME | SKY_WEATHER), w.ms / 1000.0f, 1);
}

int NetGuest(void) { return g_game.on && !g_game.host && WireMe() > 0; }

/* what the things ask (eck_things.c) */
BYTE *NetMine(void) { return Mine(); }
int NetLed(const BYTE *who) { return g_led && PuppetOf(who) != NULL; }
int NetHere(int place) { return place == WireMe() || (WireHere(place) && g_others[place].locale == *(int *)GAME(LOCALE)); }
int NetTell(void) { return g_game.tell; }
int NetEvery(void) { return g_game.every; }
int NetDelay(void) { return g_game.delay; }

int NetPlay(int place, double *play)
{
    const Puppet *p = &g_puppets[place];
    if (!p->used || !p->who || !p->playing)
        return 0;
    *play = p->play;
    return 1;
}

BYTE *NetBody(int from, int of, DWORD id)
{
    Puppet *p = of == OF_PLAYER ? &g_puppets[from] : from == 0 ? CreatureOf(id) : NULL;
    return p && p->used ? p->who : NULL;
}

int NetNumber(const BYTE *who, DWORD *id)
{
    if (who == Mine())
    {
        *id = (DWORD)WireMe();
        return OF_PLAYER;
    }
    if (!g_game.host || NetLed(who) || !PTRAT(who, 0x10A0))
        return 0;
    *id = NumberOf(who);
    return OF_CREATURE;
}

int NetAny(const BYTE *who, DWORD *id)
{
    const Puppet *p = g_led ? PuppetOf(who) : NULL;
    if (!p)
        return NetNumber(who, id);
    *id = p->id;
    return p->creature ? OF_CREATURE : OF_PLAYER;
}

const char *NetNameOf(const BYTE *who)
{
    int i;
    if (g_led)
        for (i = 0; i < MAX_PLAYERS; i++)
            if (g_puppets[i].used && g_puppets[i].who == who)
                return WireName(i);
    return NULL;
}

/* ------------------------------------------------------------------ the creatures of the host */

static BYTE *g_all[1000];

/* one who is being made for a player, or for a creature of the host, and is not led yet */
static int IsMade(const BYTE *who)
{
    const BYTE *record = PTRAT(who, 0x10A0);
    int i;
    for (i = 0; i < MAX_PUPPETS; i++)
        if (g_puppets[i].used && !g_puppets[i].who && (g_puppets[i].record == record || (g_puppets[i].asked && !g_puppets[i].record)))
            return 1;
    return 0;
}

/* a guest: everybody of the level who is no player is the host's, and stands till the host tells of him */
static void TakeCreatures(BYTE *scene)
{
    int n = People(scene, g_all, 1000), i, k = CREATURES, taken = 0;
    for (i = 0; i < n; i++)
    {
        BYTE *who = g_all[i];
        Puppet *p;
        if (who == Mine() || who == PTRAT(GAME(PLAYER), 0) || PuppetOf(who) || !PTRAT(who, 0x10A0) || IsMade(who))
            continue;
        while (k < MAX_PUPPETS && g_puppets[k].used)
            k++;
        if (k == MAX_PUPPETS)
            break;
        p = &g_puppets[k];
        memset(p, 0, sizeof *p);
        p->id = NumberOf(who);
        p->creature = 1;
        p->delay = g_game.delay;
        p->heard = GetTickCount();
        p->used = 1;
        if (!LeadHim(p, who))
            memset(p, 0, sizeof *p);
        else
            taken++;
    }
    if (taken)
        Log("net %d creatures are the host's", taken);
}

static struct { DWORD id, sent; float was[6]; DWORD state; } g_sent[1024];

/* the host: snapshots of the creatures, those near a guest oftener, one who lies or stands still once a second */
static void TellCreatures(BYTE *scene, DWORD now)
{
    static BYTE packet[SHOT_PACKET];
    static Shot s;
    static BYTE bytes[SHOT_MOST];
    int n = People(scene, g_all, 1000), i, k, have = 0, sent = 0;
    for (i = 0; i < n && sent < 24; i++)
    {
        BYTE *who = g_all[i], *end;
        DWORD id, wait;
        float near_ = 1e12f, now_[6];
        int slot, size, still = 1, parts = (int)U32AT(who, 0x910);
        if (who == Mine() || PuppetOf(who) || !PTRAT(who, 0x10A0) || parts < 2 || parts > PARTS || IsMade(who))
            continue;
        id = NumberOf(who);
        for (slot = (int)(id * 2654435761u >> 22), k = 0; k < 1024 && g_sent[slot].id && g_sent[slot].id != id; k++)
            slot = (slot + 1) & 1023;
        if (k == 1024)
            continue;
        end = PTRAT(PTRAT(who, 0x918), (parts - 1) * 8);
        memcpy(now_, who + 0x2C4, 12);
        memcpy(now_ + 3, end + 0x2C4, 12);
        for (k = 0; k < 6; k++)
            still &= fabsf(now_[k] - g_sent[slot].was[k]) < 0.25f;
        still &= g_sent[slot].state == U32AT(who, 0xDF4);
        for (k = 1; k < MAX_PLAYERS; k++)
            if (g_puppets[k].used && g_puppets[k].who)
            {
                float x = F32AT(g_puppets[k].who, 0x2C4) - now_[0], z = F32AT(g_puppets[k].who, 0x2CC) - now_[2];
                if (x * x + z * z < near_)
                    near_ = x * x + z * z;
            }
        wait = still ? 1000 : (DWORD)(g_game.every * 12 * (near_ < 1500.0f * 1500 ? 1 : near_ < 3000.0f * 3000 ? 3 : 8));
        if (g_sent[slot].id && now - g_sent[slot].sent + 2 < wait)
            continue;
        if (!ReadBody(who, &s))
        {
            if (g_game.tell > 2)
                Log("net %X not read: %d parts", id, parts);
            continue;
        }
        size = Pack(&s, bytes);
        if (have + 5 + size > SHOT_PACKET)
        {
            WireShot(packet, have);
            have = 0;
        }
        packet[have] = OF_CREATURE;
        memcpy(packet + have + 1, &id, 4);
        memcpy(packet + have + 5, bytes, size);
        have += 5 + size;
        sent++;
        g_sent[slot].id = id;
        g_sent[slot].sent = now;
        g_sent[slot].state = s.state;
        memcpy(g_sent[slot].was, now_, sizeof now_);
    }
    if (have)
        WireShot(packet, have);
}

static struct { DWORD id, since, last, asked; } g_unknown[64];

/* a creature this copy has not: it has come since the level began. The host is asked who that is. One of the level's own (0x80000000) this copy makes itself, sooner or later (SEEN: three
   seconds after the level began, with two games starting on one computer): it is asked for only when it has not come for some time, else there would be two of it */
static void WhoIs(DWORD id)
{
    static int next;
    DWORD now = GetTickCount();
    int i;
    for (i = 0; i < 64 && g_unknown[i].id != id; i++)
        ;
    if (i == 64)
        i = next++ & 63;
    if (g_unknown[i].id != id || now - g_unknown[i].last > 5000)
    {
        g_unknown[i].id = id;
        g_unknown[i].since = now;
        g_unknown[i].asked = 0;
    }
    g_unknown[i].last = now;
    if (((id & 0x80000000) && now - g_unknown[i].since < 4000) || (g_unknown[i].asked && now - g_unknown[i].asked < 3000))
        return;
    g_unknown[i].asked = now | 1;
    WireSay(0, SAY_WHO, &id, 4);
}

typedef struct { BYTE *record; DWORD id; int to; } Asked;

static char TellWho(void *data)
{
    Asked *a = (Asked *)data;
    __try
    {
        int size = 0;
        BYTE *look = LookOf(a->record, &size), *all = look ? (BYTE *)malloc(size + 4) : NULL;
        if (all)
        {
            memcpy(all, &a->id, 4);
            memcpy(all + 4, look, size);
            WireSay(a->to, SAY_BEING, all, size + 4);
        }
        free(all);
        free(look);
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("net fault who");
    }
    free(a);
    return 0;
}

static Puppet *CreatureOf(DWORD id)
{
    int i;
    for (i = CREATURES; i < MAX_PUPPETS; i++)
        if (g_puppets[i].used && g_puppets[i].id == id)
            return &g_puppets[i];
    return NULL;
}

/* (0 — in no level: in the menu) */
static void Where_(int to)
{
    int where[2], here = g_scene && *(volatile DWORD *)GAME(IN_LEVEL) == 3;
    where[0] = here ? *(int *)GAME(LOCALE) : 0;
    where[1] = here ? *(int *)GAME(GATE) : -1;
    WireSay(to, SAY_WHERE, where, sizeof where);
}

static int g_was_in;        /* a guest who has been let in */
static DWORD g_lost;        /* since when he has no host */
static int g_no_said, g_kept;       /* the word of a refusal has been said; his story has been kept as it was before the game together */
static char g_no[MOST_ABOUT + 16];  /* a refusal, for the menu */

/* ------------------------------------------------------------------ into another level, all together */

/* Whoever goes through a way out leads everybody: the host tells the others where he goes as he goes; a guest at a way out asks the host to go (the host counts the level, and nobody is to be
   where he is not). Who has come into the game while the host was elsewhere is taken to him */
typedef char (*TravelFn)(DWORD *way);
typedef struct { int locale, gate, who; } Way;
static TravelFn g_travel;
static int g_led_away;              /* this copy goes where it was told to go */
static Way g_way;
static DWORD g_way_since, g_apart;  /* since when it is about to go; since when the host is elsewhere */

static int Friends(void)
{
    int i;
    for (i = 0; i < MAX_PLAYERS; i++)
        if (i != WireMe() && WireHere(i))
            return 1;
    return 0;
}

/* the main thread, in the place of the game's: way — the level, the gate, marks */
static char OnTravel(DWORD *way)
{
    int i;
    if (way && *(volatile DWORD *)GAME(IN_LEVEL) && WireMe() >= 0 && Friends())
    {
        Way w;
        w.locale = (int)way[0];
        w.gate = (int)way[1];
        w.who = g_led_away ? g_way.who : WireMe();
        if (g_game.host)
            WireSay(WIRE_ALL, SAY_GO, &w, sizeof w);
        else if (!g_led_away && g_others[0].locale == *(int *)GAME(LOCALE))
        {
            WireSay(0, SAY_GO, &w, sizeof w);
            ((void (*)(void *))GAME(0xEDD0))(way);
            Log("net asks to go to %d", w.locale);
            return 0;
        }
        Log("net goes to %d gate %d", w.locale, w.gate);
    }
    /* the level is about to be written into the save: without those who are here only for the network (their bodies the game leaves out by itself) */
    if (way && *(volatile DWORD *)GAME(IN_LEVEL) && WorkerIdle())
        __try
        {
            for (i = 0; i < MAX_PUPPETS; i++)
                if (g_puppets[i].used && g_puppets[i].record && g_puppets[i].who)
                {
                    Traces t;
                    TracesOf(g_puppets[i].record, &t);
                    Erase(&t);
                }
        }
        __except (EXCEPTION_EXECUTE_HANDLER)
        {
            Log("net fault traces");
        }
    return g_travel(way);
}

/* the main thread: whoever lies without feeling comes to himself first; out of another's body as the game itself does it at a way out */
static char Follow(void *data)
{
    BYTE *me = PTRAT(GAME(PLAYER), 0), *own = PTRAT(GAME(POSSESSED), 0);
    DWORD *way = NULL;
    int waited = (int)(GetTickCount() - g_way_since);       /* (it may be one before the beginning: that is never nought) */
    if (!g_way_since || waited > 40000 || g_way.locale == *(int *)GAME(LOCALE))
    {
        g_way_since = 0;
        return 0;
    }
    __try
    {
        if (me && *(volatile DWORD *)GAME(IN_LEVEL) && waited > 700)
        {
            if (own)
                ((void (*)(BYTE *))GAME(0x1E5AD0))(own);
            else if (!(U32AT(me, 0xDF4) & 0xA00))
            {
                ((void (*)(DWORD **, __int64))GAME(0xED70))(&way, 12);
                way[0] = (DWORD)g_way.locale;
                way[1] = (DWORD)g_way.gate;
                way[2] = 0;
                g_way_since = 0;
                g_led_away = 1;
                ((TravelFn)GAME(0x1250E0))(way);
                g_led_away = 0;
                return 0;
            }
        }
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("net fault follow");
        g_led_away = 0;
        g_way_since = 0;
        return 0;
    }
    Later(Follow, data);
    return 0;
}

static void Go(const Way *w)
{
    if (g_way_since || w->locale == *(int *)GAME(LOCALE) || w->locale < 1 || w->locale > 64)
        return;
    g_way = *w;
    g_way_since = GetTickCount() | 1;
    if (w->who >= 0 && w->who < MAX_PLAYERS && w->who != WireMe())
        SayTo(TOLD_AWAY, WireName(w->who));
    Later(Follow, NULL);
}

/* a guest whose host is in another level, and nothing takes him there */
static void Apart(void)
{
    DWORD now = GetTickCount();
    if (g_game.host || WireMe() < 1 || !WireHere(0) || !g_others[0].locale || g_others[0].locale == *(int *)GAME(LOCALE) || g_way_since)
        g_apart = 0;
    else if (!g_apart)
        g_apart = now | 1;
    else if ((int)(now - g_apart) > 5000)
    {
        Way w;
        w.locale = g_others[0].locale;
        w.gate = g_others[0].gate;
        w.who = 0;
        g_apart = 0;
        Go(&w);
    }
}

static void Heard(const Message *m)
{
    int from = m->from;
    if (from < 0 || from >= MAX_PLAYERS)
        return;
    switch (m->type)
    {
    case NEWS_PLACE:
        Log("net place %d", from);
        g_was_in = 1;
        g_lost = 0;
        g_look_again = 1;
        Where_(WIRE_ALL);
        break;
    case NEWS_CAME:
        Log("net player %d came: %.*s", from, m->size, m->data);
        SayTo(TOLD_CAME, WireName(from));
        g_look_again = 1;
        Where_(from);
        if (g_game.host && TimePace() < 1000)
            TellTime(from, TimePace(), 0, 0);
        break;
    case NEWS_GONE:
        Log("net player %d gone", from);
        SayTo(TOLD_GONE, WireName(from));
        g_others[from].locale = 0;
        ThingsGone(from);
        if (from == g_tempo_of)
            TimeAlone();
        break;
    case NEWS_LOST:
    case NEWS_NO:
        Log("net %s: %.*s", m->type == NEWS_NO ? "refused" : "lost", m->size, m->data);
        if (m->type == NEWS_NO)
        {
            strncpy_s(g_no, sizeof g_no, (const char *)m->data, _TRUNCATE);
            /* (the kit's own test goes on trying: the host may change his mind, but the word is said once) */
            if (!g_no_said++ && strncmp(g_no, "full", 4))
                SayTo(!strncmp(g_no, "content", 7) ? TOLD_CONTENT : TOLD_VERSION, "");
        }
        else if (g_was_in)
        {
            SayTo(TOLD_LOST, "");
            g_lost = GetTickCount() | 1;
        }
        g_was_in = 0;
        TimeAlone();
        for (from = 0; from < MAX_PLAYERS; from++)
        {
            g_others[from].locale = 0;
            ThingsGone(from);
        }
        break;
    case SAY_LOOK:
        if (m->size > MOST_LOOK || m->size < 8)
            break;
        free(g_others[from].look);
        g_others[from].look = (BYTE *)malloc(m->size);
        g_others[from].look_size = g_others[from].look ? m->size : 0;
        if (g_others[from].look)
            memcpy(g_others[from].look, m->data, m->size);
        g_others[from].changed = 1;
        Log("net look of %d: %d", from, m->size);
        break;
    case SAY_WHERE:
        if (m->size == 8)
        {
            memcpy(&g_others[from].locale, m->data, 4);
            memcpy(&g_others[from].gate, m->data + 4, 4);
            if (g_others[from].locale != *(int *)GAME(LOCALE))
                ThingsGone(from);
            else if (g_game.host)
            {
                Sky now;
                if (TimePace() < 1000)
                    TellTime(from, TimePace(), 0, 0);
                if (SkyNow(&now))
                    NetSky(from, &now, SKY_TIME | SKY_WEATHER, 0);
            }
        }
        Log("net player %d is in %d", from, g_others[from].locale);
        break;
    case SAY_BLOW:
        if (m->size == sizeof(Blow) && g_others[from].locale == *(int *)GAME(LOCALE))
            Struck(from, (const Blow *)m->data);
        break;
    case SAY_STEP:
        if (m->size >= (int)sizeof(Deed) - 3 && g_others[from].locale == *(int *)GAME(LOCALE))
            Done(from, (const Deed *)m->data, m->size);
        break;
    case SAY_SOUND:
        if (m->size == sizeof(Sound) && g_others[from].locale == *(int *)GAME(LOCALE))
            Sounds(from, (const Sound *)m->data);
        break;
    case SAY_SKY:
        if (g_others[from].locale == *(int *)GAME(LOCALE))
            SkyCame(m);
        break;
    case SAY_TIME:
        if (m->size == sizeof(Tempo))
        {
            Tempo t;
            memcpy(&t, m->data, sizeof t);
            /* (an ability is felt by those who are there; the keys are for everybody) */
            if (t.ms <= 0)
                g_tempo_of = from;
            if (t.ms <= 0 || g_others[from].locale == *(int *)GAME(LOCALE))
                TimeTold(t.keys, t.slow, t.ms);
        }
        break;
    case SAY_WHO:
        if (g_game.host && m->size == 4 && g_scene)
        {
            Asked *a = (Asked *)malloc(sizeof *a);
            BYTE *who;
            if (!a)
                break;
            memcpy(&a->id, m->data, 4);
            who = PersonById(g_scene, a->id);
            a->to = from;
            a->record = who ? PTRAT(who, 0x10A0) : NULL;
            if (a->record)
                Later(TellWho, a);
            else
                free(a);
        }
        break;
    case SAY_BEING:
        if (from == 0 && !g_game.host && m->size > 12 && m->size <= MOST_LOOK + 4)
        {
            Puppet *p;
            DWORD id;
            int i;
            memcpy(&id, m->data, 4);
            if (CreatureOf(id))
                break;
            for (i = CREATURES; i < MAX_PUPPETS && g_puppets[i].used; i++)
                ;
            if (i == MAX_PUPPETS)
                break;
            p = &g_puppets[i];
            memset(p, 0, sizeof *p);
            p->look = (BYTE *)malloc(m->size - 4);
            if (!p->look)
                break;
            memcpy(p->look, m->data + 4, m->size - 4);
            p->look_size = m->size - 4;
            p->id = id;
            p->creature = 1;
            p->delay = g_game.delay;
            p->heard = GetTickCount();
            p->used = 1;            /* he is made when the next snapshot says where */
            Log("net a new one: %X", id);
        }
        break;
    case SAY_GO:
        if (m->size == sizeof(Way) && (from == 0 || g_game.host) && g_others[from].locale == *(int *)GAME(LOCALE))
            Go((const Way *)m->data);
        break;
    default:
        ThingsHeard(from, m->type, m->data, m->size);
    }
}

/* a snapshot of another player: his body here is made when there is none yet, or another when he looks otherwise */
static void Other(int from, const Shot *s)
{
    Puppet *p = &g_puppets[from], *c = &g_puppets[COMING + from];
    if (!g_others[from].look || g_others[from].locale != *(int *)GAME(LOCALE))
        return;
    g_others[from].shots++;
    if (!g_others[from].seen)
    {
        BYTE *me = PTRAT(GAME(PLAYER), 0);
        float x = F32AT(me, 0xADC) - s->place[0], z = F32AT(me, 0xAE4) - s->place[2];
        g_others[from].seen = 1;
        if (WireMe() > 0 && !g_settled && (x * x + z * z < 130 * 130 || (from == 0 && x * x + z * z > 2500.0f * 2500)))
        {
            /* everybody comes in at one place, and one who comes later is taken to the host */
            int apart = x * x + z * z > 130 * 130;
            float there[3];
            there[0] = s->place[0];
            there[1] = apart ? s->place[1] + s->feet[1] : F32AT(me, 0xAE0);
            there[2] = s->place[2];
            Log("net steps %s: %d", apart ? "to the host" : "aside", StandBeside(me, there, 150));
        }
    }
    if (p->used && !p->leaving)
        Take(p, s);
    if (c->used && !c->leaving)
        Take(c, s);
    if (g_others[from].changed && !c->used && (!p->used || (p->who && !p->leaving)))
    {
        memset(c, 0, sizeof *c);
        c->look = (BYTE *)malloc(g_others[from].look_size);
        if (!c->look)
            return;
        memcpy(c->look, g_others[from].look, g_others[from].look_size);
        c->look_size = g_others[from].look_size;
        g_others[from].changed = 0;
        c->id = (DWORD)from + 1;
        c->delay = g_game.delay;
        c->used = 1;
        c->asked = SIM_NOW() | 1;
        Take(c, s);
        Later(Make, c);
    }
}

/* the game keeps its bodies in a grid of the level, cells of six metres (FUN_100080cd0): whoever is told to be out of it is not */
int NetInside(const float place[3])
{
    BYTE *me = Mine(), *world = me ? PTRAT(me, 0x4D0) : NULL;
    int x, z;
    if (!world || !(fabsf(place[0]) < 1e6f) || !(fabsf(place[2]) < 1e6f) || !(fabsf(place[1]) < 20000))
        return 0;
    x = (int)floorf(place[0] / 600) + (int)U32AT(world, 0x98);
    z = (int)floorf(place[2] / 600) + (int)U32AT(world, 0x9C);
    return x > 0 && x < (int)U32AT(world, 0x90) - 1 && z > 0 && z < (int)U32AT(world, 0x94) - 1;
}

static void ShotCame(int from, const BYTE *data, int size)
{
    static Shot s;
    const BYTE *p = data, *end = data + size;
    while (p + 5 < end)
    {
        int what = p[0], n;
        DWORD id;
        memcpy(&id, p + 1, 4);
        if (what == OF_THING)
        {
            n = ThingsShot(from, id, p + 5, (int)(end - p) - 5);
            if (!n)
                return;
            p += 5 + n;
            continue;
        }
        n = Unpack(p + 5, (int)(end - p) - 5, &s);
        if (!n)
            return;
        p += 5 + n;
        if (!NetInside(s.place))
            continue;
        if (what == OF_PLAYER && from >= 0 && from < MAX_PLAYERS && from != WireMe())
            Other(from, &s);
        else if (what == OF_CREATURE && from == 0 && !g_game.host && g_settled && g_others[0].locale == *(int *)GAME(LOCALE))
        {
            Puppet *c = CreatureOf(id);
            if (!c)
            {
                /* (those the level began with are found by this copy itself: see TakeCreatures) */
                if (SIM_NOW() - g_arrived > 3000)
                    WhoIs(id);
            }
            else
            {
                Take(c, &s);
                if (!c->who && !c->record && !c->asked && c->look)
                {
                    c->asked = SIM_NOW() | 1;
                    Later(Make, c);
                }
            }
        }
    }
}

/* nobody dies for good in a game together: whoever is struck down for the last time lies without feeling, as one whose vigour is gone, and comes to himself in ten seconds. With a friend
   beside him for some of them he rises with a quarter of his health, alone with a tenth */
#define LIES 10000
static void Falls(BYTE *me, DWORD now)
{
    static DWORD fell, helped, last;
    static int saved;
    float most = F32AT(me, 0x103C);
    int i;
    if (!(U32AT(me, 0xDF4) & 0x800))
    {
        if (fell && saved && F32AT(me, 0xD5C) < most * 0.3f)
        {
            float to = most * (helped >= 3000 ? 0.25f : 0.1f);
            if (F32AT(me, 0xD5C) < to)
                F32AT(me, 0xD5C) = to;
            if (F32AT(me, 0xD58) < to)
                F32AT(me, 0xD58) = to;
            Log("net rises %s", helped >= 3000 ? "with a friend" : "alone");
        }
        fell = helped = 0;
        saved = 0;
        return;
    }
    if (!fell)
    {
        fell = now | 1;
        last = now;
    }
    if (F32AT(me, 0xD5C) < max(most * 0.05f, 0.02f))
    {
        /* (less than a hundredth is dead for the game) */
        F32AT(me, 0xD5C) = max(most * 0.05f, 0.02f);
        U32AT(me, 0x12A4) |= 0x10;
        if (U32AT(me, 0xDF4) == 0xA00 && U32AT(me, 0x1044) == 0xFFFFFFFF)
            U32AT(me, 0x1044) = now + LIES;
        if (!saved)
        {
            Log("net fell");
            SayTo(TOLD_FELL, "");
        }
        saved = 1;
    }
    for (i = 0; i < MAX_PLAYERS; i++)
        if (g_puppets[i].used && g_puppets[i].who && !(U32AT(g_puppets[i].who, 0xDF4) & 0x200))
        {
            float x = F32AT(g_puppets[i].who, 0x2C4) - F32AT(me, 0x2C4), z = F32AT(g_puppets[i].who, 0x2CC) - F32AT(me, 0x2CC);
            if (x * x + z * z < 250.0f * 250)
            {
                helped += now - last;
                break;
            }
        }
    last = now;
}

static DWORD g_taken;       /* when the creatures of the level were looked through */

/* nothing is left of the game together that has been: the next one begins as the first did */
static void Fresh(void)
{
    int i;
    for (i = 0; i < MAX_PLAYERS; i++)
        free(g_others[i].look);
    memset(g_others, 0, sizeof g_others);
    memset(g_sent, 0, sizeof g_sent);
    memset(g_unknown, 0, sizeof g_unknown);
    g_look_sign = g_look_asked = 0;
    g_look_again = 0;
    g_tempo_of = -1;
    g_was_in = g_no_said = g_kept = g_settled = g_led_away = 0;
    g_way_since = g_apart = g_lost = g_taken = 0;
    g_no[0] = 0;
}

/* the thread of the world: the game together has been ended while the level goes on. Whoever was here for the network goes, the creatures think for themselves */
static void Over(void)
{
    int i;
    for (i = 0; i < MAX_PLAYERS; i++)
    {
        ThingsGone(i);
        if (g_puppets[i].used && g_puppets[i].who)
            Leave(&g_puppets[i]);
        if (g_puppets[COMING + i].used && g_puppets[COMING + i].who)
            Leave(&g_puppets[COMING + i]);
    }
    for (i = CREATURES; i < MAX_PUPPETS; i++)
        if (g_puppets[i].used)
            Free(&g_puppets[i]);
    ThingsLevel(NULL);
    TimeAlone();
    Fresh();
    g_game.on = g_game.host = 0;
    InterlockedExchange(&g_over, 0);
    Log("net over");
}

static char Keeps(void *data)
{
    (void)data;
    SlotsKeep();
    return 0;
}

static void Together(BYTE *player)
{
    static int step;
    static BYTE bytes[SHOT_PACKET];
    static Shot s;
    Message *m;
    int from, n, i;
    DWORD now = SIM_NOW();
    while ((m = WireHear()) != NULL)
    {
        Heard(m);
        free(m);
    }
    while ((n = WireShotHear(&from, bytes, sizeof bytes)) > 0)
        ShotCame(from, bytes, n);
    for (i = 0; i < MAX_PLAYERS; i++)
    {
        if (g_others[i].locale == *(int *)GAME(LOCALE))
        {
            Changes(i);
            continue;
        }
        g_others[i].changed = 1;
        if (g_puppets[i].used && g_puppets[i].who)
            Leave(&g_puppets[i]);
        if (g_puppets[COMING + i].used && g_puppets[COMING + i].who)
            Leave(&g_puppets[COMING + i]);
    }
    if (!g_game.host && g_others[0].locale != *(int *)GAME(LOCALE))
        for (i = CREATURES; i < MAX_PUPPETS; i++)
            if (g_puppets[i].used)
                Free(&g_puppets[i]);
    if (WireMe() < 0)
        return;
    if (!g_settled)
    {
        /* he has seen everybody who is here, or somebody is silent */
        int all = 1;
        for (i = 0; i < MAX_PLAYERS; i++)
            if (i != WireMe() && WireHere(i) && !g_others[i].seen && (g_others[i].locale == *(int *)GAME(LOCALE) || !g_others[i].locale))
                all = 0;
        if (WireMe() != 0 && !all && now - g_arrived < 4000)
            return;
        g_settled = 1;
        g_taken = 0;
    }
    Falls(Mine(), now);
    ThingsStep(now);
    if (g_game.host)
        TellCreatures(g_scene, now);
    else if (g_others[0].locale == *(int *)GAME(LOCALE))
    {
        if (now - g_taken >= 1000)
        {
            g_taken = now;
            TakeCreatures(g_scene);
            /* one the host tells nothing of, though he tells of others, is there no more */
            for (i = CREATURES; i < MAX_PUPPETS; i++)
                if (g_puppets[i].used && GetTickCount() - g_puppets[i].heard > 8000 && g_puppets[0].used && GetTickCount() - g_puppets[0].heard < 500)
                    Leave(&g_puppets[i]);
        }
    }
    if (g_game.tell && now - g_told >= 2000)
    {
        g_told = now;
        Log("net me %.0f %.0f %.0f", F32AT(player, 0x2C4), F32AT(player, 0x2C8), F32AT(player, 0x2CC));
        for (i = 0; i < MAX_PUPPETS; i++)
            if (g_puppets[i].used && g_puppets[i].who)
            {
                Puppet *p = &g_puppets[i];
                const Shot *last = Newest(p);
                Log("net sees %X at %.0f %.0f %.0f late %.0f ms shots %d trip %d off %.1f", p->id, F32AT(p->who, 0x2C4), F32AT(p->who, 0x2C8), F32AT(p->who, 0x2CC), last ? last->time - p->play : 0,
                    i < MAX_PLAYERS ? g_others[i].shots : 0, i < MAX_PLAYERS ? WireTrip(i) : 0, p->off);
                if (i < MAX_PLAYERS)
                    g_others[i].shots = 0;
            }
    }
    if (now - g_look_asked >= 500)
    {
        g_look_asked = now;
        Later(TellLook, NULL);
    }
    if (++step % g_game.every == 0 && ReadBody(Mine(), &s))
    {
        DWORD id = (DWORD)WireMe();
        bytes[0] = OF_PLAYER;
        memcpy(bytes + 1, &id, 4);
        WireShot(bytes, 5 + Pack(&s, bytes + 5));
    }
}

/* ------------------------------------------------------------------ before each step of the world */

static char Tick(void *data)
{
    __try
    {
        BYTE *player = PTRAT(GAME(PLAYER), 0), *scene = player ? SceneOf(player) : NULL;
        static DWORD began, was;
        DWORD level = LevelNow(scene);
        int i;
        (void)data;
        LaterWatch();
        if (scene && *(volatile DWORD *)GAME(IN_LEVEL))
            ZonesMend(scene);
        if (scene != g_scene || level != was)
        {
            was = level;
            /* another level: whoever was led in the old one is gone with it */
            for (i = 0; i < MAX_PUPPETS; i++)
                if (g_puppets[i].used)
                    Forget(&g_puppets[i]);
            g_scene = scene;
            began = SIM_NOW();
            g_arrived = began;
            g_settled = 0;
            for (i = 0; i < MAX_PLAYERS; i++)
            {
                g_others[i].seen = 0;
                g_others[i].changed = 1;        /* whoever was led has gone with the old level */
            }
            ThingsLevel(scene);
            if (g_game.on && scene)
                Where_(WIRE_ALL);
        }
        if (player && scene && SIM_NOW() - began > 1000 && *(volatile DWORD *)GAME(IN_LEVEL))
        {
            if (g_mirror.on)
                Mirror(player);
            if (g_game.on && g_over)
                Over();
            if (g_game.on)
            {
                /* (a guest who came with a story of his own goes where the host is: his own stays as it was) */
                if (g_offered && !g_game.host && !g_kept)
                {
                    g_kept = 1;
                    Later(Keeps, NULL);
                }
                Apart();
                Together(player);
            }
            for (i = 0; i < MAX_PUPPETS; i++)
                if (g_puppets[i].used && !g_puppets[i].who && g_puppets[i].record)
                    Lead(&g_puppets[i]);
                else if (g_puppets[i].leaving > 1)
                    g_puppets[i].leaving--;
                else if (g_puppets[i].leaving && LeavesNow())
                    TakeAway(&g_puppets[i]);
        }
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        /* (whoever was led is found again among the people of the level before the host tells of him) */
        Log("net fault tick");
        g_led = 0;
        memset(g_puppets, 0, MAX_PUPPETS * sizeof *g_puppets);
        memset(g_find, 0, sizeof g_find);
        g_taken = 0;
        g_arrived = SIM_NOW();
    }
    ((QueueFn)GAME(0x1A890))(GAME(SIM_QUEUE), Tick, NULL);
    return 0;
}

/* the main thread: a game together that was begun out of the menu ends when its player is back there, or when a guest has had no host for a minute */
static int g_left, g_played;            /* he has left the first menu since it was begun; he has been in a level */
static void Ends(void)
{
    DWORD state = *(volatile DWORD *)GAME(IN_LEVEL);
    if (g_over && state == 1)
    {
        /* (ended out of the menu of a level whose world has not made a step since: it is gone with the level) */
        g_game.on = g_game.host = 0;
        Fresh();
        InterlockedExchange(&g_over, 0);
        Log("net over in the menu");
    }
    if (!g_offered || !NetOn())
        return;
    g_played |= state == 3;
    if (state != 1)
        g_left = 1;
    else if (g_left && g_played)
        NetEnd();
    else if (g_left && MenuGather())
        /* (he has thought better of the hero he was making: the others still wait for him) */
        g_left = 0;
    if (g_lost && state != 1 && (int)(GetTickCount() - g_lost) > 60000)
        NetEnd();
}

/* The main thread, while he is in no level: in the first menu, where he makes his hero. Who the others are is heard at once; what goes on in their level is nobody's business who is not there, and it does not wait for
   him either (a hundred old steps would sound at once as he comes) */
static void Aside(void)
{
    static BYTE bytes[SHOT_PACKET];
    static DWORD since;
    DWORD state = *(volatile DWORD *)GAME(IN_LEVEL), now = GetTickCount();
    Message *m;
    int from;
    /* (the thread of the world may still be at work in the level he leaves. The kit's own game together goes straight into a level: what there is to say is said there) */
    if (!g_offered || !NetOn() || state == 3 || state == 0)
        since = now;
    if (!g_offered || now - since < 500)
        return;
    while ((m = WireHear()) != NULL)
    {
        if (m->type < WIRE_OWN || m->type == SAY_LOOK || m->type == SAY_WHERE)
            Heard(m);
        free(m);
    }
    while (WireShotHear(&from, bytes, sizeof bytes) > 0)
        ;
}

/* a game together does not stand still: the menu of one of them (0x499860 — how many ask for a pause) stops nobody's world, his own neither. What is taken away here is given back when it
   is asked for no more, or when he is alone again. While a level goes away and another comes the game waits as it always does */
static char Goes(void *data)
{
    static int taken;
    volatile int *asked = (volatile int *)GAME(0x499860);
    int i, together = 0;
    (void)data;
    Ends();
    Aside();
    for (i = 0; i < MAX_PLAYERS; i++)
        together |= i != WireMe() && WireHere(i);
    if (together && g_scene && *(volatile DWORD *)GAME(IN_LEVEL))
    {
        if (*asked > 0)
        {
            taken += *asked;
            *asked = 0;
        }
        else if (*asked < 0 && taken > 0)
        {
            int back = -*asked < taken ? -*asked : taken;
            taken -= back;
            *asked += back;
        }
    }
    else if (taken > 0)
    {
        *asked += taken;
        taken = 0;
    }
    ((QueueFn)GAME(0x1A890))(GAME(MAIN_QUEUE), Goes, NULL);
    return 0;
}

/* ------------------------------------------------------------------ the beginning */

static int Load(const wchar_t *dir)
{
    wchar_t path[MAX_PATH];
    char line[256];
    FILE *f;
    int any = 0, menu = 0;
    _snwprintf_s(path, MAX_PATH, _TRUNCATE, L"%s\\eck_net.txt", dir);
    if (_wfopen_s(&f, path, L"rb") || !f)
        return 0;
    if (!fgets(line, sizeof line, f) || strncmp(line, "eck-net 1", 9))
    {
        Log("net off file=not-ours-or-newer");
        fclose(f);
        return 0;
    }
    while (fgets(line, sizeof line, f))
    {
        line[strcspn(line, "\r\n")] = 0;
        if (sscanf_s(line, "mirror %f %f %d %d", &g_mirror.x, &g_mirror.z, &g_mirror.delay, &g_mirror.every) == 4)
            any = g_mirror.on = g_mirror.every > 0;
        else if (sscanf_s(line, "host %127s %d %d", g_game.at, (unsigned)sizeof g_game.at, &g_game.port, &g_game.most) == 3)
            any = g_game.on = g_game.host = 1;
        else if (sscanf_s(line, "join %127s %d", g_game.at, (unsigned)sizeof g_game.at, &g_game.port) == 2)
            any = g_game.on = 1;
        else if (sscanf_s(line, "menu %d %d", &g_offered_port, &g_offered_most) == 2)
            menu = g_offered_port > 0 && g_offered_port < 65536 && g_offered_most > 1 && g_offered_most <= MAX_PLAYERS;
        else if (sscanf_s(line, "mod %d", &g_by_mod) == 1)
            ;
        else if (sscanf_s(line, "only %127s", g_game.at, (unsigned)sizeof g_game.at) == 1)
            ;       /* (for a try on one computer: nothing goes out) */
        else if (!strncmp(line, "say ", 4))
            SayLine(line + 4, 0);
        else if (!strncmp(line, "en say ", 7))
            SayLine(line + 7, 1);
        else if (!strncmp(line, "name ", 5))
            strncpy_s(g_game.name, NAME, line + 5, _TRUNCATE);
        else if (sscanf_s(line, "content %x", &g_game.content) == 1 || sscanf_s(line, "shots %d %d", &g_game.every, &g_game.delay) == 2 || sscanf_s(line, "tell %d", &g_game.tell) == 1)
            ;
    }
    if (g_game.every < 1 || g_game.every > 50 || g_game.delay < 0 || g_game.delay > 1000)
    {
        g_game.every = 3;
        g_game.delay = 90;
    }
    if (g_game.port < 1 || g_game.port > 65535)
        g_game.on = 0;
    fclose(f);
    g_offered = menu && !g_game.on;
    return any || g_offered;
}

static BYTE *g_of_image;
static wchar_t g_of_dir[MAX_PATH];

void NetLoad(BYTE *image, const wchar_t *dir)
{
    int right = Load(dir) && PlacesRight(image, Places, sizeof Places / sizeof Places[0], "net");
    g_offered &= right;
    g_wanted = right && !g_offered;
    g_of_image = image;
    wcscpy_s(g_of_dir, MAX_PATH, dir);
}

int NetWanted(void) { return g_wanted; }
/* the item of the first menu: in a player's copy «Сетевая игра» is one of the kit's mods (0.9.79, the user's point 91), switched on and off in the menu «Моды» */
int NetThere(void) { return g_offered && (!g_by_mod || ModsFeature("network") == 1); }
int NetOn(void) { return g_game.on && !g_over; }
int NetHosts(void) { return g_game.host; }
const char *NetAt(void) { return g_offered ? g_game.at : ""; }

int NetOffered(int *port, int *most)
{
    if (port)
        *port = g_offered_port;
    if (most)
        *most = g_offered_most;
    return g_offered;
}

/* what of the game's a game together leads away; 1 — it is done */
static int Hooks(void)
{
    static int done;
    if (done)
        return done > 0;
    done = -1;
    g_wanted = 1;
    if ((g_puppets = (Puppet *)calloc(MAX_PUPPETS, sizeof *g_puppets)) == NULL || !MotionsStart(g_of_image, g_of_dir) || !QueuesReady())
    {
        g_wanted = 0;
        return 0;
    }
    LaterBegin();
    SoundsBegin();
    if (g_game.on || g_offered)
    {
        ThingsBegin(g_of_image);
        g_travel = (TravelFn)Detour(0x1250E0, 10, (void *)OnTravel);
        if (!g_travel)
            Log("net travel off");
    }
    ((QueueFn)GAME(0x1A890))(GAME(SIM_QUEUE), Tick, NULL);
    if (g_game.on || g_offered)
        ((QueueFn)GAME(0x1A890))(GAME(MAIN_QUEUE), Goes, NULL);
    done = 1;
    return 1;
}

/* ------------------------------------------------------------------ out of the menu */

/* (the list of the mods has it in a copy with mods, the file of the network in the kit's test copy) */
DWORD NetPrint(void) { return ModsPrint() ? ModsPrint() : g_game.content; }

static int Begins(const char *name, int port, int host)
{
    if (!g_offered || !Hooks())
        return 0;
    NetEnd();
    /* (the one before is still being ended by the thread of the world) */
    if (g_game.on)
        return 0;
    Fresh();
    g_left = g_played = 0;
    strncpy_s(g_game.name, NAME, name, _TRUNCATE);
    g_game.port = port;
    g_game.host = host;
    return 1;
}

int NetHost(const char *name, int port)
{
    if (!Begins(name, port, 1))
        return 0;
    WirePatience(1);
    if (!WireHost(g_game.at, port, g_game.name, NetPrint(), ModsAbout(), g_offered_most))
    {
        g_game.host = 0;
        return 0;
    }
    g_game.on = 1;
    Log("net game is open, mods %08lX", NetPrint());
    return 1;
}

int NetJoin(const char *name, const char *to, int port)
{
    if (!Begins(name, port, 0))
        return 0;
    WirePatience(1);
    if (!WireJoin(to, port, g_game.name, NetPrint(), ModsAbout()))
        return 0;
    g_game.on = 1;
    Log("net goes to a game, mods %08lX", NetPrint());
    return 1;
}

void NetEnd(void)
{
    if (!g_game.on || g_over)
        return;
    WireEnd();
    if (*(volatile DWORD *)GAME(IN_LEVEL) == 3 && g_scene)
    {
        InterlockedExchange(&g_over, 1);
        return;
    }
    g_game.on = g_game.host = 0;
    Fresh();
    Log("net over in the menu");
}

const char *NetHears(void) { return NetOn() && g_no[0] ? g_no : NULL; }

/* ------------------------------------------------------------------ */

void NetStart(BYTE *image, const wchar_t *dir)
{
    (void)image;
    (void)dir;
    /* (the places are compared now, before other parts of the module lead some of them away) */
    if ((!g_wanted && !g_offered) || !GamePlaces())
    {
        g_wanted = g_offered = 0;
        return;
    }
    if (g_offered)
    {
        Log("net offered port=%d most=%d", g_offered_port, g_offered_most);
        return;
    }
    if (!Hooks())
        return;
    if (g_game.on && !(g_game.host ? WireHost(g_game.at, g_game.port, g_game.name, g_game.content, "", g_game.most) : WireJoin(g_game.at, g_game.port, g_game.name, g_game.content, "")))
    {
        Log("net off wire=none");
        g_game.on = 0;
    }
    Log("net on mirror=%d game=%s", g_mirror.on, !g_game.on ? "no" : g_game.host ? "host" : "guest");
}
