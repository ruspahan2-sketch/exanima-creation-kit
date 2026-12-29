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
#include "eck_mend.h"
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
#define NOTHING_BUILT 0x100
#define LIES 0xA00              /* +0xDF4: he is falling, lies, is dead */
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
    {"Head", 0x163BB0, 24, "53 57 56 41 54 41 55 48 8D 64 24 D0 48 89 CB 48 83 BB 48 0D 00 00 00 0F"},
    {"Joints", 0x89D80, 24, "53 57 56 41 54 41 55 41 56 41 57 48 8D A4 24 40 FF FF FF 66 0F 7F B4 24"},
    {"Zone", 0xAF630, 24, "53 57 56 48 8D 64 24 D0 48 89 CB 48 8B 7B 28 48 8B 73 60 F3 0F 10 87 B4"},
    {"Map", 0xAC2A0, 24, "55 48 89 E5 48 8D 64 24 A0 48 89 5D D0 48 89 75 D8 48 89 CB 48 C7 45 F0"},
    {"Unmap", 0xAC570, 24, "53 48 8D 64 24 E0 48 89 CB 48 8B 43 28 8B 80 F8 0D 00 00 83 E0 02 76 20"},
    {"Near", 0xAF810, 24, "55 48 89 E5 48 8D A4 24 40 FF FF FF 48 89 9D 70 FF FF FF 48 89 B5 78 FF"},
    {"Faces", 0xBE710, 24, "53 57 56 41 54 41 55 41 56 48 8D A4 24 78 FF FF FF 66 0F 7F 74 24 30 66"},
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
    {"NoCompanion", 0x17B5B0, 24, "53 30 C0 8B 15 C7 54 37 00 83 EA 01 85 D2 7C 50 41 B8 FF FF FF FF 66 90"},
    {"ActorIndex", 0x1BA3C0, 24, "53 57 56 B8 FF FF FF FF 45 31 DB 44 8B 41 08 41 83 E8 01 EB 4E 0F 1F 00"},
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
    BYTE rests;                     /* a creature nobody is near to: it is out of the world there, and may be here */
    BYTE marks, look;               /* how he stands (STANDS_…); which way he looks, 256 to the whole turn */
    BYTE mood[4];                   /* a creature: what its mind feels, for whoever senses minds (Feels) */
    BYTE aims;                      /* he winds up a power or holds it: what he aims at, from the pelvis */
    float aim[3];
    float power, way[BLADES][3];
} Shot;

/* of his stance, for the minds of those who look at him: he goes (+0x12EA), he is ready to fight (+0x12F6), he runs (+0x10F4, 4); a power hides him (+0xDF8, 0x10000 and 0x20000); a golem
   that waits for an alarm */
#define STANDS_GOES 1
#define STANDS_READY 2
#define STANDS_RUNS 4
#define STANDS_HIDDEN 0x18
#define STANDS_ASLEEP 0x20
#define STEPS_AT 6              /* the two highest bits: how many steps he has taken, modulo four (Trod) */
#define HIDDEN 0x30000
#define SHOT_HEAD 53
#define SHOT_MOST (SHOT_HEAD + PARTS * 6 + THINGS * 12 + 4 + BLADES * 6 + 6)
#define FARTHEST 4000.0f        /* what somebody aims at is told so far from him at most: the way there is what counts */

static BYTE *BladeOf(BYTE *who, int i)
{
    BYTE *held = i < (int)U32AT(who, 0x920) ? PTRAT(who, 0x928 + i * 8) : NULL;
    return held ? ((BYTE * (*)(BYTE *)) GAME(0x157220))(held) : NULL;
}

/* where he aims with a power, as his mind has answered the effect last: the player's by the mouse, a creature's by its foe (the two functions 0x160 of a mind) */
static void Aims(BYTE *who, Shot *s)
{
    BYTE *mind = U32AT(who, 0x1240) ? PTRAT(who, 0xD40) : NULL;
    float *at, far_ = 0;
    int i;
    if (!mind)
        return;
    at = (float *)(mind + (PTRAT(PTRAT(mind, 0), 0x160) == GAME(0xAF260) ? 0x920 : 0x854));
    if (!Sane(at, 3, 1e6f))
        return;
    for (i = 0; i < 3; i++)
    {
        s->aim[i] = at[i] - s->place[i];
        far_ += s->aim[i] * s->aim[i];
    }
    far_ = sqrtf(far_);
    for (i = 0; i < 3 && far_ > FARTHEST; i++)
        s->aim[i] *= FARTHEST / far_;
    s->aims = 1;
}

/* What the mind of a creature feels, as the game reads it for one who senses minds (FUN_1001dfaf0: the light about its head): how alert it is, its anger, how it is roused, its fear. In the game of a guest that mind stands
   still, and he would see everybody calm */
static const struct { WORD at; float step; } Moods[4] = {{0x74, 0.4f}, {0x78, 0.05f}, {0x7C, 0.01f}, {0x974, 0.05f}};

static void Feels(const BYTE *mind, BYTE mood[4])
{
    int i;
    for (i = 0; i < 4; i++)
    {
        float v = F32AT(mind, Moods[i].at) + (i == 3 ? F32AT(mind, 0x978) - F32AT(mind, 0x7B4) : 0);
        mood[i] = v > 0 ? (BYTE)min(v / Moods[i].step + 0.5f, 255.0f) : 0;
    }
}

/* The steps of whoever is counted here. The game sounds a step in the step of its owner (FUN_1001760f0 as he walks, FUN_1001603f0 in a fight, FUN_100178350), and nobody counts that of a body that is led. So its own
   game tells the others how many he has taken, and they sound them (Treads). Till 0.9.85 the feet of such a body knocked on the floor instead */
#define WALKERS 256
static struct { const BYTE *who; DWORD steps; } g_walkers[WALKERS];

static DWORD *StepsOf(const BYTE *who, int add)
{
    unsigned k = (unsigned)((ULONG_PTR)who >> 4) * 2654435761u >> 24, n;
    for (n = 0; n < WALKERS && g_walkers[k].who; k = (k + 1) & (WALKERS - 1), n++)
        if (g_walkers[k].who == who)
            return &g_walkers[k].steps;
    if (!add || n >= WALKERS / 2)
        return NULL;
    g_walkers[k].who = who;
    return &g_walkers[k].steps;
}

static int ReadBody(BYTE *who, Shot *s)
{
    const DWORD *steps;
    int n = (int)U32AT(who, 0x910), i, k;
    /* (+0x4C8 is 0 of one who lies without feeling: his body is there all the same) */
    if (n < 2 || n > PARTS)
        return 0;
    memset(s, 0, sizeof *s);
    s->time = SIM_NOW();
    s->state = U32AT(who, 0xDF4);
    s->film = (BYTE)MotionLed(who);
    s->posture = (BYTE)((MotionEvades(who) ? POSTURE_EVADES : 0) | (MotionGuarded(who) > 0.4f ? POSTURE_GUARDS : 0));
    s->rests = PTRAT(who, 0xD40) && !U32AT(PTRAT(who, 0xD40), 0x50);
    s->slot = (BYTE)U32AT(who, 0x9B8);
    /* (one who lies plays none: it says how far a friend has raised him, eck_fallen.c) */
    s->phase = s->state & 0x800 ? (who == NetMine() ? FallenRaised() : 0) : F32AT(who, 0xA28);
    s->yaw = atan2f(F32AT(who, 0xA48), F32AT(who, 0xA50));
    s->look = (BYTE)(int)floorf(atan2f(F32AT(who, 0xCB0), F32AT(who, 0xCB8)) * (128 / 3.14159265f) + 0.5f);
    steps = StepsOf(who, 0);
    s->marks = (BYTE)((steps ? *steps & 3 : 0) << STEPS_AT | (who[0x12EA] ? STANDS_GOES : 0) | (who[0x12F6] ? STANDS_READY : 0) | (U32AT(who, 0x10F4) & 4 ? STANDS_RUNS : 0) | (U32AT(who, 0xDF8) & HIDDEN) >> 13 | (AlarmSleeps(who) ? STANDS_ASLEEP : 0));
    s->parts = (BYTE)n;
    memcpy(s->place, who + 0x2C4, 12);
    for (i = 0; i < 3; i++)
    {
        s->feet[i] = F32AT(who, 0xADC + i * 4) - s->place[i];
        s->eyes[i] = F32AT(who, 0xB34 + i * 4) - s->place[i];
    }
    Aims(who, s);
    if (who != NetMine() && PTRAT(who, 0xD40))
        Feels(PTRAT(who, 0xD40), s->mood);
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
    p[9] = (BYTE)(s->things | s->film << 3 | s->blades << 4 | s->rests << 6 | s->aims << 7);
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
    *p++ = s->marks;
    *p++ = s->look;
    memcpy(p, s->mood, 4);
    p += 4;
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
    for (i = 0; i < 3 && s->aims; i++)
        p = Put16(p, s->aim[i], 8);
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
    s->blades = p[9] >> 4 & 3;
    s->rests = p[9] >> 6 & 1;
    s->aims = p[9] >> 7;
    s->parts = p[10] & 63;
    s->posture = (BYTE)(p[10] >> 6 << 1);
    if (s->parts < 2 || s->parts > PARTS || s->blades > BLADES)
        return 0;
    for (n = SHOT_HEAD + s->parts * 6 + (s->blades ? 4 + s->blades * 6 : 0) + (s->aims ? 6 : 0), i = 0; i < THINGS; i++)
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
    s->marks = *p++;
    s->look = *p++;
    memcpy(s->mood, p, 4);
    p += 4;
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
    for (i = 0; i < 3 && s->aims; i++)
        p = Get16(p, &s->aim[i], 8);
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
    DWORD last, heard, rests;       /* rests: since when he need not be in the world here, | 1 */
    int playing, posed, fresh;      /* posed: 1 — for the first time, 2 — he was at the step before as well */
    float gap;                      /* so many milliseconds are between two of his snapshots */
    int known, missed;              /* a guest: he has been found in the host's list; so many lists have come without him since */
    int leaving;                    /* he is on his way out: so many steps more he stands out of everybody's reach */
    LONG unseen;                    /* the windows that show him are to be shut before he goes (StoresUnseen) */
    int faults;                     /* so many of his steps have failed */
    float off;                      /* how far from the pose the body was held at the last step, centimetres */
    int stands;                     /* he is on his feet: his own game has counted what is built already */
    float held;                     /* the part of him that was kept farthest from where it was put at the last step, */
    int caught, loose;              /* for so many steps one has been; so many he went through everything the last time, */
    DWORD freed;                    /* and when that was */
    float pose[PARTS + THINGS][4][3], place[3], shift[3];
    float put[PARTS + THINGS][3], give[PARTS + THINGS][3];  /* the middle of a part as it was put at the last step, and how far it has given way to whoever runs into it */
    float weight[PARTS];            /* one through the mass of his parts */
    int light;                      /* a clip leads him: he moves nobody here (the same in his own game) */
    int posture;                    /* how he holds himself there (NetPosture) */
    int steps;                      /* how many he has taken there, modulo four; 4 - it is known */
    float fast;                     /* centimetres a step of the world, along the ground */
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

static int g_every = 3, g_first_delay = 90;     /* a snapshot once in so many steps; how much later it is shown till the way is measured */
static int g_mirror_delay = -1;     /* the kit's own try in one game: so much later the double follows */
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

/* The game takes whoever has fallen under -5000 out of the level (0x88D30). A player who falls down a bottomless chasm is told of by his own game till a friend has him beside himself: his body here waits higher */
#define DEEPEST -4500.0f
#define HIGH_ENOUGH -2500.0f    /* and one who is made begins so high at least */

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
    /* (one who stood still is told of once a second: that says nothing of how often he will be) */
    if (last && p->count && s->time - last->time < 600)
        p->gap = max(p->gap * 0.9f, (float)(s->time - last->time));
    p->shots[p->count & (KEPT - 1)] = *s;
    p->shots[p->count & (KEPT - 1)].place[1] = max(s->place[1], DEEPEST);
    p->count++;
    p->heard = GetTickCount();
}

/* ------------------------------------------------------------------ how far behind the others are shown */

/* What comes from another copy is shown a little later than it could be, so that the next word is there before it is needed: by as much as the way between the two asks for. The way is measured by the clocks
   of the two worlds: how much later than the quickest of the last seconds a snapshot comes. Whoever plays in one home network sees the other a twentieth of a second late, over a bad line it may be a
   third (till 0.9.80 it was nine hundredths for everybody: over a line that shakes the bodies jumped) */
#define LAG_LEAST 48
#define LAG_MOST 400
#define LAG_WINDOWS 4           /* of a second each */
static struct { int begun, at; DWORD since, last, marked; int first, least, most, wide[LAG_WINDOWS], came, lost, came_all, lost_all; float delay, went[LAG_WINDOWS], pace; } g_lag[MAX_PLAYERS];

static DWORD g_arrived;                 /* when this level began, by the clock of the world */

/* a snapshot of another player's own body has come: they are taken every time, so what is missing has been lost */
static void Came(int from, DWORD time)
{
    DWORD now = SIM_NOW();
    int late = (int)(now - time), every = g_every * 12, gap, need, i;
    if (!g_lag[from].begun || (int)(now - g_lag[from].since) > 5000 || (int)(now - g_lag[from].since) < 0)
    {
        memset(&g_lag[from], 0, sizeof g_lag[from]);
        g_lag[from].begun = 1;
        g_lag[from].since = now;
        g_lag[from].first = g_lag[from].least = g_lag[from].most = late;
        g_lag[from].delay = (float)g_first_delay;
        g_lag[from].last = g_lag[from].marked = time;
        g_lag[from].pace = 1;
        for (i = 0; i < LAG_WINDOWS; i++)
            g_lag[from].went[i] = 1;
        return;
    }
    gap = (int)(time - g_lag[from].last);
    if (gap > 0)
    {
        g_lag[from].came++;
        g_lag[from].came_all++;
        if (gap > every + every / 2 && gap < 1000)
        {
            int lost = (gap + every / 2) / every - 1;
            g_lag[from].lost += lost;
            g_lag[from].lost_all += lost;
        }
        g_lag[from].last = time;
    }
    if (now - g_lag[from].since > 1000)
    {
        /* A computer that does not keep the pace lets its world go slower, for as long as it is so (FUN_10008bce0): the other's clock is then quicker than this one's all the time. One second of it is a hitch, and is
           caught up with; four in a row are the pace he is shown at */
        float pace = 1e9f;
        g_lag[from].went[g_lag[from].at] = (float)(int)(time - g_lag[from].marked) / (float)(now - g_lag[from].since);
        g_lag[from].marked = time;
        for (i = 0; i < LAG_WINDOWS; i++)
            if (fabsf(g_lag[from].went[i] - 1) < fabsf(pace - 1))
                pace = g_lag[from].went[i];
        g_lag[from].pace = fabsf(pace - 1) < 0.1f || pace < 0.1f || pace > 6 ? 1 : pace;
        g_lag[from].since = now;
        g_lag[from].at = (g_lag[from].at + 1) % LAG_WINDOWS;
        g_lag[from].first = g_lag[from].least = g_lag[from].most = late;
        g_lag[from].wide[g_lag[from].at] = 0;
        g_lag[from].came = g_lag[from].came * 7 / 8;
        g_lag[from].lost = g_lag[from].lost * 7 / 8;
    }
    g_lag[from].least = min(g_lag[from].least, late);
    g_lag[from].most = max(g_lag[from].most, late);
    /* What the way makes late comes back. When one of the two worlds goes slower than the other, each snapshot is later than the one before (or sooner), and that is not the way's doing: of the width what has not come
       back is taken away. (SEEN: a computer that went at six tenths of the pace showed everybody 400 ms late, on a way that needed 60) */
    i = g_lag[from].at;
    g_lag[from].wide[i] = max(g_lag[from].wide[i], g_lag[from].most - g_lag[from].least - abs(late - g_lag[from].first));
    for (need = i = 0; i < LAG_WINDOWS; i++)
        need = max(need, g_lag[from].wide[i]);
    need += every + 12;
    /* (with one of a hundred lost there is to be room for a missing one) */
    if (g_lag[from].lost * 100 > g_lag[from].came)
        need += every;
    need = need < LAG_LEAST ? LAG_LEAST : need > LAG_MOST ? LAG_MOST : need;
    /* it grows at once and goes back slowly, so that a hitch now and then does not make the others hurry and tarry; the hitches of a level that has just been read come once, and are forgotten sooner */
    g_lag[from].delay = need > g_lag[from].delay ? (float)need
                                                 : max((float)need, g_lag[from].delay - (now - g_arrived < 20000 ? max(0.3f, (g_lag[from].delay - need) * 0.015f) : 0.3f));
}

static float Lag(int place) { return place >= 0 && place < MAX_PLAYERS && g_lag[place].begun ? g_lag[place].delay : (float)g_first_delay; }

static int LagOf(const Puppet *p)
{
    float own = Lag(p->creature ? 0 : (int)(p->id & 0xFF) - 1) + max(p->gap - g_every * 12, 0);
    return (int)min(own, LAG_MOST);
}

static float PaceOf(const Puppet *p)
{
    int place = p->creature ? 0 : (int)(p->id & 0xFF) - 1;
    return place >= 0 && place < MAX_PLAYERS && g_lag[place].begun ? g_lag[place].pace : 1;
}

/* So far nobody flies in that time (milliseconds): forty metres a second. Whoever is farther was set down there at once - beside a friend, out of a chasm, at another place of a level. Led along the way between the two
   places he went through walls and people at two kilometres a second and threw everybody he met twenty metres (SEEN) */
static int Jumps(const float a[3], const float b[3], double ms)
{
    float x = b[0] - a[0], y = b[1] - a[1], z = b[2] - a[2], most = 100 + 4 * (float)(ms > 0 ? ms : 0);
    return x * x + y * y + z * z > most * most;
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
    if (Jumps(a->place, b->place, b->time - a->time))
    {
        /* (he stands at the one till he stands at the other) */
        if (u < 1)
            *out = *a;
        return 1;
    }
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
    out->marks = a->marks;
    out->look = a->look;
    memcpy(out->mood, a->mood, 4);
    out->slot = a->slot;
    out->blades = a->blades;
    out->hot = a->hot;
    out->first = a->first;
    out->kind = a->kind;
    out->power = a->power;
    memcpy(out->way, a->way, sizeof out->way);
    out->aims = a->aims;
    for (i = 0; i < 3; i++)
        out->aim[i] = b->aims ? a->aim[i] + (b->aim[i] - a->aim[i]) * u : a->aim[i];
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
    if (p->posed)
        p->fast += (min(sqrtf((places[0][0] - p->place[0]) * (places[0][0] - p->place[0]) + (places[0][2] - p->place[2]) * (places[0][2] - p->place[2])), 20.0f) - p->fast) * 0.05f;
    memcpy(p->place, places[0], 12);
    p->posed = p->posed ? 2 : 1;
}

/* Whoever lies still falls asleep after a while, as every body of the game does (the bits 1 and 8 of +8), and nothing moves a part of him then: he is woken when he is to be elsewhere. (Till 0.9.82 a dead man who had
   lain for a minute stayed where he was in the other games, wherever he was dragged: SEEN) */
#define SLEEPS 9
#define ELSEWHERE 3.0f
static void Stirs(const Puppet *p)
{
    int i, k;
    if (!(U32AT(p->who, 8) & SLEEPS) || !PTRAT(p->who, 0x420))
        return;
    for (i = 0; i < p->parts; i++)
        for (k = 0; k < 3; k++)
            if (fabsf(p->pose[i][0][k] - F32AT(p->part[i], 0x120 + k * 4)) > ELSEWHERE)
            {
                ((void (*)(BYTE *, int))GAME(0x7E3A0))(p->who, *(int *)GAME(0x2AE6D0));
                return;
            }
}

/* Whoever strikes (the state 2) has a weapon he strikes with (+0x988): the game reads it, without a look whether it is there, of him whom a blow meets and of the foe one wards off (FUN_100158ef0,
   FUN_100162f80). A led body is told to strike before its blades are told, and its hands may be given something else in the middle of it, which leaves the weapon at nought (FUN_100155480, FUN_100155a20;
   SEEN: read at an empty address in the guest's game). So he strikes with what is in his hands, or not at all */
static void Armed(BYTE *who)
{
    if (U32AT(who, 0xDF4) != 2 || PTRAT(who, 0x988))
        return;
    if (U32AT(who, 0x920) && PTRAT(who, 0x928))
        PTRAT(who, 0x988) = PTRAT(who, 0x928);
    else
        U32AT(who, 0xDF4) = 0;
}

static void Treads(Puppet *p, int steps);

/* what the rest of the game reads of him: what is left of him, what he does; the blow he strikes. The weapons of the host's creatures wound here whom they meet here: it is this game
   that shows their blow to this player, and he parries what he sees. What other players' weapons meet, their own games tell */
static void States(Puppet *p, const Shot *s)
{
    BYTE *who = p->who;
    int i;
    Treads(p, s->marks >> STEPS_AT);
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
    F32AT(who, 0xA28) = s->state & 0x800 ? 0 : s->phase;
    who[0x12EA] = s->marks & STANDS_GOES ? 1 : 0;
    who[0x12F6] = s->marks & STANDS_READY ? 1 : 0;
    U32AT(who, 0x10F4) = (U32AT(who, 0x10F4) & ~4u) | (s->marks & STANDS_RUNS ? 4 : 0);
    U32AT(who, 0xDF8) = (U32AT(who, 0xDF8) & ~HIDDEN) | (DWORD)(s->marks & STANDS_HIDDEN) << 13;
    /* (whoever is led has the mind of a creature: what it aims at stands there) */
    for (i = 0; i < 3 && s->aims && PTRAT(who, 0xD40); i++)
        F32AT(PTRAT(who, 0xD40), 0x920 + i * 4) = p->place[i] + s->aim[i];
    if (p->creature && PTRAT(who, 0xD40))
    {
        BYTE *mind = PTRAT(who, 0xD40);
        for (i = 0; i < 4; i++)
            F32AT(mind, Moods[i].at) = s->mood[i] * Moods[i].step;
        F32AT(mind, 0x978) = F32AT(mind, 0x7B4) = 0;
        if (AlarmShown(who, s->marks & STANDS_ASLEEP))
            for (i = 0; i < p->parts; i++)
            {
                p->weight[i] = F32AT(p->part[i], 0x54);
                F32AT(p->part[i], 0x54) *= p->light ? 400 : 1;
            }
    }
    F32AT(who, 0xCB0) = sinf(s->look * (3.14159265f / 128));
    F32AT(who, 0xCB4) = 0;
    F32AT(who, 0xCB8) = cosf(s->look * (3.14159265f / 128));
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
    Armed(who);
}

/* Whom and what he touches here: nothing at all when he has just been put somewhere, is on his way out or waits to take another's place.
   What is built - walls, floors, stairs - whoever is on his feet does not touch either: his own game has counted that, and here it could only keep him back. Between two snapshots he goes straight, and that way leads
   through a corner his own game took him round; the collisions of the game look where a part was the step before, so what has once got to the other side of a wall or a floor stays there for good, whatever pose it is to
   have. SEEN (the user's point 115, «creatures stand like posts at the other player's, and at mine they are not there»): a man of exanima02 stood half under the planks for as long as anybody looked in the guest's
   world, and walked about in the host's. Whoever lies touches the floor: his fall is heard, and only what lies on something goes to rest. What he holds touches walls: a blade rings on them */
static void Thin(Puppet *p)
{
    DWORD all = p->fresh > 0 || p->leaving || (p >= &g_puppets[COMING] && p < &g_puppets[CREATURES]) ? TOUCHES_NOTHING : 0, him = p->stands ? all | NOTHING_BUILT : all;
    int i;
    for (i = 0; i < p->parts; i++)
        if ((U32AT(p->part[i], 8) & TOUCHES_NOTHING) != him)
            U32AT(p->part[i], 8) = (U32AT(p->part[i], 8) & ~TOUCHES_NOTHING) | him;
    for (i = 0; i < THINGS; i++)
    {
        BYTE *t = PTRAT(p->who, Held[i]);
        if (t && PTRAT(t, 0x580) == p->who && (int)U32AT(t, 0x468) < 0)
            U32AT(t, 8) = (U32AT(t, 8) & ~TOUCHES_NOTHING) | all;
    }
}

/* What holds him back all the same - a door that stands otherwise here, a table, somebody in a narrow place - has him for good when it has come between him and his place. So whoever is kept half a step off for a third
   of a second is set down where he is to be, and goes through everything for a moment; for a longer one when it happens again at once */
#define CAUGHT 40.0f
#define CAUGHT_FOR 30           /* steps of the world */
#define LOOSE_MOST 160
static void Caught(Puppet *p, DWORD now)
{
    float held = p->held;
    p->held = 0;
    if (p->posed < 2 || p->fresh > 0 || p->leaving)
        return;
    p->caught = held > CAUGHT ? p->caught + 1 : max(p->caught - 1, 0);
    if (p->caught < CAUGHT_FOR)
        return;
    p->loose = p->loose && now - p->freed < 5000 ? min(p->loose * 2, LOOSE_MOST) : 4;
    p->freed = now;
    p->caught = 0;
    p->posed = 0;
    p->fresh = p->loose;
    Thin(p);
    if (NetTell())
        Log("net %X was held %.0f cm off: loose for %d steps", p->id, held, p->loose);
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

/* What else the game's own step keeps of where somebody is: his head, what others see of him, which way he turns. The minds of those who fight him aim there and look for him there, and he who wants
   to say something finds only those whose eyes he sees. (Till 0.9.82 all of it stayed where the body had been made. SEEN: a guest could speak with nobody who had walked a few steps since) */
#define HEAD_ABOVE 131.0f       /* what the game takes for one who has just been put somewhere (FUN_100170810) */
static void Whereabouts(BYTE *who)
{
    static const WORD places[] = {0xA14, 0xA30, 0xBDC};
    int i;
    for (i = 0; i < 3; i++)
        memcpy(who + places[i], who + 0xAB4, 12);
    F32AT(who, 0xBE0) += HEAD_ABOVE;
    memcpy(who + 0xCC0, who + 0xCB0, 12);
    memcpy(who + 0xCFC, who + 0xCB0, 12);
    memcpy(who + 0xB58, who + 0xB34, 12);
    memcpy(who + 0xC94, who + 0xADC, 12);
    memcpy(who + 0xC44, who + 0xBE8, 12);
    ((void (*)(BYTE *))GAME(0x163BB0))(who);
}

/* His mark on the map the walkers find their way by: the game takes it away before each step of everybody, and sets it anew where he stands, unless he walks (FUN_1000b4570, FUN_1000bfea0). (Till 0.9.82
   it stayed where the body had been made: they went round nobody there, and through him where he stood) */
#define MAP_CELL 0.0333333f
static void Marked(BYTE *who, BYTE *mind)
{
    BYTE *map = PTRAT(GAME(0x49C200), 0);
    float x, z;
    if (!map)
        return;
    ((void (*)(BYTE *))GAME(0xAC570))(mind);
    x = (int)U32AT(map, 0x10) * 0.5f + F32AT(who, 0xAB4) * MAP_CELL;
    z = (int)U32AT(map, 0x14) * 0.5f + F32AT(who, 0xABC) * MAP_CELL;
    /* (whoever stands at the very edge of the map is taken out of the level by the game: that is his own game's to do) */
    if (U32AT(who, 0xDF4) != 1 && x > 8 && z > 8 && x < (int)U32AT(map, 0x10) - 8 && z < (int)U32AT(map, 0x14) - 8)
        ((void (*)(BYTE *))GAME(0xAC2A0))(mind);
}

/* Whom he has before him, as the game writes it down for its own player at every step: who is near and to be seen, how near, and how much he faces them. A creature is on its guard against whoever
   faces it, and reads that in HIS mind (FUN_1000ab060). (Till 0.9.82 the mind of a led body kept nothing. SEEN: a creature of the host that flew at the host after two seconds stood before a guest
   and did nothing till it was struck) */
static void Sees(BYTE *mind)
{
    ((void (*)(BYTE *))GAME(0xAF810))(mind);
    ((void (*)(BYTE *))GAME(0xBE710))(mind);
}

static void Forget(Puppet *p);

/* nobody leads him any longer: he is as every body of the game is */
static void Solid(Puppet *p)
{
    p->fresh = p->leaving = p->stands = 0;
    __try
    {
        Thin(p);
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("net fault solid %X", p->id);
    }
}

/* The game takes a creature nobody is near to out of the world, and it is his own mind that does it (FUN_1000b4570). The mind of one who is led does not come to that: till 0.9.84 whoever had once been in a guest's
   world stayed there, however long he had been resting in the host's. SEEN: the host's game had fallen and come back, and there were 33 in the guest's world where the host's had 9: its steps took twice as long.
   So it is done here in the same way. What brings him back is his mind, which is asked while he is out (NetAwake, eck_awake.c) */
#define RESTS_AFTER 3000
static void Rests(Puppet *p, BYTE *mind, DWORD now)
{
    BYTE *who = p->who;
    if (!p->creature || p->leaving || U32AT(mind, 0x50) != 1 || (U32AT(who, 0xDF4) & 0x800) || (U32AT(who, 0xDF8) & 0x10) || !Newest(p) || NetAwake(who, AwakeNear(mind)))
    {
        p->rests = 0;
        return;
    }
    if (!p->rests)
        p->rests = now | 1;
    if ((int)(now - p->rests) < RESTS_AFTER)
        return;
    p->rests = 0;
    U32AT(mind, 0x50) = 2;
    ((void (*)(BYTE *))GAME(0x14F100))(who);        /* his voice and the sounds of his hands */
    ((QueueFn)GAME(0x1A890))(GAME(MAIN_QUEUE), (JobFn)GAME(0xAAB60), mind);
    U32AT(mind, 0x968) = 0x50;
}

static void Step(Puppet *p)
{
    BYTE *who = p->who, *mind;
    const Shot *newest;
    DWORD now = SIM_NOW(), passed;
    Shot s;
    passed = now - p->last;
    p->last = now;
    if (passed > 400 && p->posed)
    {
        /* he was out of the world, or the game stood: he has not flown here from where he was */
        p->posed = p->playing = 0;
        p->fresh = max(p->fresh, 4);
        Thin(p);
    }
    if (passed > 100)
        passed = 12;
    newest = Newest(p);
    if (p->posed)
        p->off = fabsf(F32AT(who, 0x2C4) - p->place[0]) + fabsf(F32AT(who, 0x2CC) - p->place[2]);
    Caught(p, now);
    if (newest)
    {
        double want = (double)newest->time - (g_mirror_delay >= 0 ? g_mirror_delay : LagOf(p)), lack, before = p->play;
        if (!p->playing)
        {
            p->play = want;
            p->playing = 1;
        }
        p->play += passed * PaceOf(p);
        lack = want - p->play;
        /* the two clocks go side by side: what comes unevenly is made even, and only a long stop is jumped over */
        p->play = lack > 400 || lack < -400 ? want : p->play + lack * 0.03;
        if (p->play > newest->time)
            p->play = newest->time;
        if (Between2(p, &s))
        {
            if (p->posed && Jumps(p->place, s.place, p->play - before))
            {
                p->posed = 0;
                p->fresh = max(p->fresh, 4);
            }
            if (p->fresh > 0)
                p->fresh--;
            p->stands = !(s.state & LIES);
            Thin(p);
            if (s.parts != p->parts)
                return;
            Pose(p, &s);
            Stirs(p);
            States(p, &s);
            F32AT(who, 0x12B0) = 1;
            who[0x12EE] = 0;
            Face(who, s.yaw);
        }
    }
    ((void (*)(BYTE *, float *, float))GAME(0x162740))(who, (float *)(who + 0x2C4), 0);
    Whereabouts(who);
    mind = PTRAT(who, 0xD40);
    if (!mind)
        return;
    ((void (*)(BYTE *))GAME(0xAF630))(mind);
    Marked(who, mind);
    if (WireMe() == 0 && !p->creature)
        Sees(mind);
    PowersLed(who);
    Rests(p, mind, now);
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
        /* (only he is led anew, or no more; the others go on) */
        Log("net fault step of %X", p->id);
        p->posed = p->playing = 0;
        p->count = 0;
        if (++p->faults > 3)
        {
            Solid(p);
            Forget(p);
        }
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
    if (p->posed > 1)
        p->held = max(p->held, sqrtf((now[0] - p->put[b][0]) * (now[0] - p->put[b][0]) + (now[1] - p->put[b][1]) * (now[1] - p->put[b][1]) + (now[2] - p->put[b][2]) * (now[2] - p->put[b][2])));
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

/* eck_awake.c asks: is he to be in the world? -1 — he is not led; -2 — he is on his way out of the level, nothing is to be done with him; near_ — this player is near */
int NetAwake(const BYTE *who, int near_)
{
    const Puppet *p = g_led ? PuppetOf(who) : NULL;
    const Shot *s;
    if (!p)
        return -1;
    if (p->leaving)
        return -2;
    s = Newest(p);
    return near_ || !p->creature || (s && !s->rests);
}

/* he comes back into the world: the game puts his body where it thinks he is */
void NetPlace(BYTE *who)
{
    const Puppet *p = g_led ? PuppetOf(who) : NULL;
    const Shot *s = p ? Newest(p) : NULL;
    int i;
    if (!s)
        return;
    for (i = 0; i < 3; i++)
        F32AT(who, 0xADC + i * 4) = s->place[i] + s->feet[i];
    Face(who, s->yaw);
    F32AT(who, 0xA14) = F32AT(who, 0xADC);
    F32AT(who, 0xA1C) = F32AT(who, 0xAE4);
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

/* what is written of a thing here becomes this */
void ItemWrite(DWORD id, const BYTE *data, DWORD size)
{
    struct { const BYTE *data; DWORD size, room, flags, rest; } blob = {data, size, size, 0x38, 0};
    BYTE *base = id & 0xC0000000 ? ItemsOf(id) : NULL;
    int i = base ? ((int (*)(BYTE *, DWORD))GAME(0x104660))(base, id & 0x3FFFFFFF) : -1;
    if (i >= 0)
        ((void (*)(BYTE *, DWORD, void *))GAME(0x1048E0))(base, i, &blob);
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
   u32 size, the record, u32 how many, each — u32 number, its name (two u32), u32 flags, u32 size, its record. The main thread; the caller frees it */
#define LOOK_ITEM 20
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
            DWORD id = *places[i], bytes, flags, name[2];
            if (!(id & 0xC0000000) || !ItemRead(id, &data, &bytes, &flags) || (p - out) + LOOK_ITEM + bytes > MOST_LOOK)
                continue;
            StoreName(id, &name[0], &name[1]);
            memcpy(p, &id, 4);
            memcpy(p + 4, name, 8);
            memcpy(p + 12, &flags, 4);
            memcpy(p + 16, &bytes, 4);
            memcpy(p + LOOK_ITEM, data, bytes);
            p += LOOK_ITEM + bytes;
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
    RolesStrange(record);
    p += 4 + bytes;
    memcpy(&things, p, 4);
    p += 4;
    n = Carried(record, places, MOST_CARRIED);
    for (k = 0; k < things && k < MOST_CARRIED && p + LOOK_ITEM <= end; k++)
    {
        DWORD id, flags, here, name[2];
        memcpy(&id, p, 4);
        memcpy(name, p + 4, 8);
        memcpy(&flags, p + 12, 4);
        memcpy(&bytes, p + 16, 4);
        p += LOOK_ITEM;
        if (bytes > MOST_ITEM || p + bytes > end || !(name[1] & 0xC0000000) || !ItemWhole(p, bytes))
            return 0;
        here = StoreNumber(name[0], name[1], p, bytes, flags);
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
        RolesName(record, p->creature || WireMe() < 0 ? -1 : (int)(p->id & 0xFF) - 1);
        for (k = 0; k < 3; k++)
            F32AT(wish, 0xC + k * 4) = shot->place[k] + p->shift[k] + shot->feet[k];
        /* one who takes another's place is not made inside of him: they would throw each other away */
        if (p >= &g_puppets[COMING] && p < &g_puppets[CREATURES] && g_puppets[p - &g_puppets[COMING]].used)
            F32AT(wish, 0x10) += 2000;
        /* nor deep down in a chasm his player falls through just now: he falls as well till he is led */
        F32AT(wish, 0x10) = max(F32AT(wish, 0x10), HIGH_ENOUGH);
        F32AT(wish, 0x18) = shot->yaw;
        PTRAT(wish, 0x64) = NULL;       /* the things of the one the wish was for; ours are among those of the save */
        PTRAT(wish, 0x5C) = ((BYTE * (*)(void *, float *)) PTRAT(scene, 0x1D10))(PTRAT(scene, 0x1D18), (float *)(wish + 0xC));
        U32AT(wish, 0x6C) = 0x2500;     /* (0x2000 — he is not written into the game's save, as a demon that has been called) */
        U32AT(record, 0x5C) = *(DWORD *)GAME(LOCALE);
        p->record = record;
        p->asked = SIM_NOW() | 1;       /* (on a slow computer the wish itself waits for many seconds: the time to come is counted from now, not from the asking) */
        Log("net body %X is made at %.0f %.0f %.0f in a room=%d", p->id, F32AT(wish, 0xC), F32AT(wish, 0x10), F32AT(wish, 0x14), PTRAT(wish, 0x5C) != NULL);
        (*(void (**)(BYTE *))GAME(CREATE))(wish);
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("net fault make");
    }
    return 0;
}

#define FOLLOWS 4       /* what he does (+0x6C of his mind) */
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
    /* (a companion in the host's game or in a save of this copy's own is nobody's here: he would be taken along into the next level by both games) */
    if (p->creature && PTRAT(who, 0xD40) && U32AT(PTRAT(who, 0xD40), 0x6C) == FOLLOWS)
    {
        ((char (*)(BYTE *))GAME(0x17B5B0))(who);
        U32AT(PTRAT(who, 0xD40), 0x6C) = 1;
    }
    p->last = SIM_NOW();
    p->posed = 0;
    p->fresh = 4;
    p->who = who;
    Thin(p);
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
        PowersGone(p->who);
        p->unseen = StoresUnseen(p->who);
        Thin(p);
    }
}

/* somebody the world steps, by his record. (Who has been made where the level has no room - his player was falling through a chasm just then - is in the list of none, but is stepped all the same) */
static BYTE *Stepped(const BYTE *record)
{
    BYTE *me = PTRAT(GAME(PLAYER), 0), *world = me ? PTRAT(me, 0x10E8) : NULL, **all = world ? (BYTE **)PTRAT(world, 0x110) : NULL;
    int n = all ? (int)U32AT(world, 0x10C) : 0, i;
    for (i = 0; i < n; i++)
        if (all[i] && PTRAT(all[i], 0) == GAME(0x31B4C8) && PTRAT(all[i], 0x10A0) == record && !(U32AT(all[i], 8) & 0x80000))
            return all[i];
    return NULL;
}

static void Lead(Puppet *p)
{
    BYTE *who = p->record ? PersonOf(g_scene, p->record) : NULL;
    if (!who && p->record)
        who = Stepped(p->record);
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
    {
        BYTE ask = 1;
        WireSay(place, SAY_HOLDS, &ask, 1);
    }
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
static BYTE *Mine(void);
#define MOST_TRACES 512
typedef struct { DWORD id; const BYTE *record; int count; DWORD things[MOST_TRACES]; } Traces;

static void TracesOf(BYTE *record, Traces *t)
{
    DWORD *places[MOST_CARRIED];
    int n = Carried(record, places, MOST_CARRIED), bag = (int)U32AT(record, 0xF0), i;
    t->id = U32AT(record, 0x124);
    t->record = record;
    t->count = 0;
    for (i = 0; i < n; i++)
        if (*places[i] & 0xC0000000)
            t->things[t->count++] = *places[i];
    for (i = 0; i < bag && t->count < MOST_TRACES; i++)
        if (U32AT(PTRAT(record, 0xF8), (size_t)i * 12) & 0xC0000000)
            t->things[t->count++] = U32AT(PTRAT(record, 0xF8), (size_t)i * 12);
}

int NetMade(const BYTE *record)
{
    int i;
    for (i = 0; i < MAX_PUPPETS; i++)
        if (g_puppets[i].used && g_puppets[i].record == record)
            return 1;
    return 0;
}

/* somebody else here has it: this player, or a body made for another (that of the same player as well, when he has been made anew: the things are the same) */
static int Kept(DWORD number, DWORD but)
{
    static Traces of;
    BYTE *me = Mine();
    int i, k;
    for (i = -1; i < MAX_PUPPETS; i++)
    {
        BYTE *record = i < 0 ? me ? PTRAT(me, 0x10A0) : NULL : g_puppets[i].used ? g_puppets[i].record : NULL;
        if (!record || U32AT(record, 0x124) == but)
            continue;
        TracesOf(record, &of);
        for (k = 0; k < of.count; k++)
            if (of.things[k] == number)
                return 1;
    }
    return 0;
}

/* the main thread, with the worker idle */
static void Erase(const Traces *t)
{
    int i, k;
    for (i = 0; i < t->count; i++)
    {
        for (k = 0; k < i && t->things[k] != t->things[i]; k++)
            ;
        if (k == i && !Kept(t->things[i], t->id))
            ((void (*)(DWORD))GAME(0x102520))(t->things[i]);
    }
    if (t->id & 0x40000000)
    {
        /* (a player's body that has been made meanwhile has the number of the one before: it is his now) */
        BYTE *all = PTRAT(GAME(ACTORS), 0), *his;
        i = ((int (*)(BYTE *, DWORD))GAME(0x1BA3C0))(all, t->id & 0xFFFFFFF);
        his = i >= 0 ? PTRAT(PTRAT(all, 0x18), (size_t)i * 8) : NULL;
        if (i >= 0 && (!his || his == t->record))
            ((void (*)(void *, DWORD))GAME(0x1BA430))(all, t->id & 0xFFFFFFF);
    }
}

static char Erased(void *data)
{
    if (!WorkerFree())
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

/* The game takes nobody away whom others know, and so nothing of it strikes him out there: he is still the foe of whoever fights with him, whom somebody looks at, one of the twelve a mind keeps in memory, and
   a hand may hold him. All that would be read out of memory that is no more (SEEN: a fault in somebody's step some seconds after a player's body had been made anew) */
static BYTE *g_his[PARTS + 32];
static int g_his_count;

static int IsHis(const BYTE *body)
{
    int i;
    for (i = 0; i < g_his_count; i++)
        if (g_his[i] == body)
            return 1;
    return 0;
}

static void His(BYTE *body, int depth)
{
    int n, i;
    if (!body || IsHis(body) || g_his_count == sizeof g_his / sizeof g_his[0])
        return;
    g_his[g_his_count++] = body;
    n = (int)U32AT(body, 0x430);
    for (i = 0; i < n && depth < 8; i++)
        His(PTRAT(PTRAT(body, 0x438), i * 8), depth + 1);
}

/* what holds a part of him lets it go: the ties of a body are at its +0x320 (+0x31C — how many, 0x68 bytes each, the other one at +0x30), and the game takes one out in the same way (FUN_100089d80) */
static int Untie(BYTE *body, int depth)
{
    int n = (int)U32AT(body, 0x31C), all = (int)U32AT(body, 0x430), i, k = 0, gone = 0;
    BYTE *ties = PTRAT(body, 0x320);
    if (IsHis(body))
        return 0;
    if (n > 0 && n < 1000 && ties)
    {
        for (i = 0; i < n; i++)
            if (!IsHis(PTRAT(ties, i * 0x68 + 0x30)))
            {
                if (k != i)
                    memcpy(ties + k * 0x68, ties + i * 0x68, 0x68);
                k++;
            }
        gone = n - k;
        if (gone)
            U32AT(body, 0x31C) = k;
    }
    for (i = 0; i < all && depth < 8; i++)
        gone += Untie(PTRAT(PTRAT(body, 0x438), i * 8), depth + 1);
    return gone;
}

/* (one broken body among thousands is no reason to stop) */
static int Loose(BYTE *body)
{
    __try
    {
        return Untie(body, 0);
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        return 0;
    }
}

static void Strike(BYTE **at, const BYTE *who, const BYTE *mind)
{
    if (*at && (*at == who || *at == mind))
        *at = NULL;
}

static void Unknown(BYTE *who)
{
    BYTE *level = PTRAT(who, 0x10E8), *mind = PTRAT(who, 0xD40), *world = PTRAT(who, 0x4D0), **all = level ? (BYTE **)PTRAT(level, 0x110) : NULL, *hand = PTRAT(GAME(0x4EFDD0), 0);
    int n = level ? (int)U32AT(level, 0x10C) : 0, i, k, m, ties = 0;
    AbilitiesGone(who);
    MotionsGone(who);
    PlayGone(who);
    RolesGone(who);
    ((char (*)(BYTE *))GAME(0x17B5B0))(who);
    /* his own effects and those they have on others (as FUN_100168b40 ends them) */
    ((void (*)(BYTE *, int))GAME(0x156330))(who, 2);
    for (i = 0; all && i < n && n <= 1024; i++)
    {
        static const WORD Keeps_[] = {0x770, 0x778, 0x788, 0x798, 0x950};
        BYTE *him = all[i], *his = him ? PTRAT(him, 0xD40) : NULL, *seen;
        if (!him || him == who)
            continue;
        if (PTRAT(him, 0xE38) == who)
        {
            PTRAT(him, 0xE38) = NULL;
            if (his)
                U32AT(his, 0x99C) = 0;
        }
        Strike(&PTRAT(him, 0xE50), who, mind);
        if (!his)
            continue;
        for (k = 0; k < sizeof Keeps_ / sizeof Keeps_[0]; k++)
            Strike(&PTRAT(his, Keeps_[k]), who, mind);
        seen = PTRAT(his, 0x7D0);
        if (seen)
        {
            Strike(&PTRAT(seen, 0x10), who, mind);
            Strike(&PTRAT(seen, 0x18), who, mind);
        }
        /* whom he sees now, and whom he knows */
        m = (int)U32AT(his, 0x200);
        for (k = 0; k < m && m <= 16;)
            if (PTRAT(his, 0x208 + k * 8) == who)
                PTRAT(his, 0x208 + k * 8) = PTRAT(his, 0x208 + --m * 8);
            else
                k++;
        U32AT(his, 0x200) = m;
        m = (int)U32AT(his, 0x288);
        for (k = 0; k < m && m <= 12;)
        {
            BYTE *mark = his + 0x290 + k * 0x68;
            if (PTRAT(mark, 8) == mind)
            {
                if (k != --m)
                    memcpy(mark, his + 0x290 + m * 0x68, 0x68);
                continue;
            }
            Strike(&PTRAT(mark, 0x48), who, mind);
            k++;
        }
        U32AT(his, 0x288) = m;
    }
    g_his_count = 0;
    His(who, 0);
    m = (int)U32AT(who, 0x910);
    for (i = 0; i < m && i < PARTS; i++)
        His(PTRAT(PTRAT(who, 0x918), i * 8), 0);
    for (i = 0; i < THINGS; i++)
        His(PTRAT(who, Held[i]), 0);
    if (world)
        for (i = 0, n = (int)U32AT(world, 0x60), all = (BYTE **)PTRAT(world, 0x68); all && i < n; i++)
            if (all[i])
                ties += Loose(all[i]);
    if (hand && PTRAT(hand, 0x10) && IsHis(PTRAT(PTRAT(hand, 0x10), 0x160)))
    {
        PTRAT(hand, 0x10) = NULL;
        U32AT(hand, 8) = 0;
    }
    if (ties)
        Log("net %d ties of others to a body that goes", ties);
}

/* The lights about the heads, for one who senses minds: *0x56A6E0 — +8 how many rows, +0x10 the rows (0x20 bytes each, first the character, who has the number of his row, from 1, at +0x67C). The game clears a row when it
   looks over the people the next time, and by then he may be no more (SEEN: a fault at 1E0679 as a player left whom somebody sensed) */
#define SENSED 0x56A6E0

/* the main thread, which paints them: no row for one who is not in the level */
static char Unsensed(void *data)
{
    (void)data;
    __try
    {
        BYTE *sense = PTRAT(GAME(SENSED), 0), *rows = sense ? PTRAT(sense, 0x10) : NULL, *me = PTRAT(GAME(PLAYER), 0), *level = me ? PTRAT(me, 0x10E8) : NULL, **all = level ? (BYTE **)PTRAT(level, 0x110) : NULL;
        int n = rows ? (int)U32AT(sense, 8) : 0, m = all ? (int)U32AT(level, 0x10C) : 0, i, k;
        for (i = 0; i < n && n <= 1024 && all; i++)
        {
            BYTE *who = PTRAT(rows, i * 0x20);
            for (k = 0; who && k < m && all[k] != who; k++)
                ;
            if (who && (who == me || k == m))
                PTRAT(rows, i * 0x20) = NULL;
        }
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("net fault lights of the minds");
    }
    return 0;
}

/* before he goes: till the main thread has come round the own player stands in his row, whom the game never puts there (nought in the midst of the painting would be a fault as well) */
static void Unsense(BYTE *who)
{
    BYTE *sense = PTRAT(GAME(SENSED), 0), *rows = sense ? PTRAT(sense, 0x10) : NULL, *me = PTRAT(GAME(PLAYER), 0);
    int k;
    /* (0x10 — a mind that is not to be sensed: he is among the people of the level for a moment longer, and the game would give him a row again) */
    U32AT(who, 0x1228) |= 0x10;
    k = (int)U32AT(who, 0x67C);
    U32AT(who, 0x67C) = 0;
    if (!rows || !me || k < 1 || k > (int)U32AT(sense, 8))
        return;
    if (PTRAT(rows, (size_t)(k - 1) * 0x20) == who)
        PTRAT(rows, (size_t)(k - 1) * 0x20) = me;
    Later(Unsensed, NULL);
}

/* out of the level, as the game takes away one who has got out of its grid (FUN_1000ac2a0) */
static void TakeAway(Puppet *p)
{
    BYTE *who = p->who;
    if (who && !(U32AT(who, 8) & 0x80000))
    {
        Traces *t = p->record ? (Traces *)malloc(sizeof *t) : NULL;
        BYTE *mind = PTRAT(who, 0xD40);
        if (t)
        {
            TracesOf(p->record, t);
            Later(Erased, t);
        }
        __try
        {
            Unknown(who);
        }
        __except (EXCEPTION_EXECUTE_HANDLER)
        {
            /* he goes all the same: the step after this would only come to the same place again, and with it everything the two games tell each other */
            Log("net fault: whoever knew of %X", p->id);
        }
        if (mind)
        {
            ((void (*)(BYTE *))GAME(0xAF590))(mind);
            /* the mind of one who is out of the world is stepped by another function (FUN_1000aa900), which does not ask whether he leaves: he would stand among the people of the level again, and they would read what
               is no more (SEEN: faults all over the module and the end of the network's steps). 2 — on his way: nobody steps him */
            if (!U32AT(mind, 0x50))
                U32AT(mind, 0x50) = 2;
        }
        U32AT(who, 8) |= 0x80000;
        Unsense(who);
        ((void (*)(BYTE *, BYTE *, int))GAME(0x5BED0))(PTRAT(who, 0x1000), PTRAT(who, 0x18), 1);
        PowersForget(who);
        ThingsForget(who);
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
        Solid(p);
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
        g_mirror_delay = g_mirror.delay;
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
static int g_settled;
static DWORD g_aside;           /* when he has stepped aside, by the clock of the world */
static DWORD g_taken;       /* when the creatures of the level were looked through */

static struct
{
    int on, port, most, host, tell;
    char at[128], name[NAME];
    DWORD content;
} g_game = {0, 0, MAX_PLAYERS, 0, 0};
static DWORD g_told;
static DWORD g_ways;

/* ------------------------------------------------------------------ words for the player: lines «say» of the file, in the letters of the game's font */

enum { TOLD_CAME, TOLD_GONE, TOLD_LOST, TOLD_CONTENT, TOLD_VERSION, TOLD_FELL, TOLD_WAIT, TOLD_AWAY, TOLD_GIVEN, TOLD_TAKEN, TOLD_OTHERS, TOLD_COUNT = TOLD_OTHERS + 14 };
static const char *const ToldNames[TOLD_COUNT] = {"came", "gone", "lost", "content", "version", "fell", "wait", "away", "given", "taken", "alone", "down", "helps", "lies", "rises", "chasm", "price", "nobody", "carried", "silent", "quiet", "first", "salve", "elixir"};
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

static int Told(const char *what)
{
    int i;
    for (i = 0; i < TOLD_COUNT && strcmp(ToldNames[i], what); i++)
        ;
    return i;
}

const char *NetText(const char *what)
{
    int i = Told(what), english = WordsEnglish() ? 1 : 0;
    return i == TOLD_COUNT ? "" : g_told_text[english][i][0] ? g_told_text[english][i] : g_told_text[0][i];
}

void NetSay(const char *what, const char *name)
{
    int i = Told(what);
    if (i < TOLD_COUNT)
        SayTo(i, name);
}

static DWORD g_look_asked, g_look_sign, g_gear_sign;    /* of the look the others have */
static volatile LONG g_look_again;          /* somebody has come who has not seen it */

DWORD Hash(DWORD h, const void *data, size_t n)
{
    const BYTE *p = (const BYTE *)data;
    while (n--)
        h = (h ^ *p++) * 16777619u;
    return h;
}

/* what of a record is a body of its own: name, build (as far as an eye tells: a body that grows changes a little all the time), face and colours, race */
static DWORD BodySign(const BYTE *record)
{
    int build[2];
    build[0] = (int)floorf(F32AT(record, 0x2C) * 12 + 0.5f);
    build[1] = (int)floorf(F32AT(record, 0x30) * 12 + 0.5f);
    return Hash(Hash(Hash(2166136261u, record + 0xC, 0x20), build, 8), record + 0x34, 0x24);
}

/* what is on it: he is dressed and armed as he stands, by what is told of his things (eck_stores.c) */
static DWORD GearSign(const BYTE *record)
{
    int worn = (int)U32AT(record, 0x84), i;
    DWORD h = Hash(2166136261u, &worn, 4);
    for (i = 0; i < 4; i++)
        h = Hash(h, record + 0x64 + i * 8, 4);
    for (i = 0; i < worn && i < 32; i++)
        h = Hash(h, PTRAT(record, 0x88) + i * 8, 4);
    return h;
}

/* The main thread: the others are told what the player's character looks like when it is another than they know. The first byte: 1 — the body is another, it is to be made anew; 0 — it stays, what he looks like is
   only for the next one that is made (till 0.9.80 every sword drawn made the whole body anew) */
static char TellLook(void *data)
{
    (void)data;
    __try
    {
        BYTE *player = Mine(), *record = player ? PTRAT(player, 0x10A0) : NULL, *look, *m;
        DWORD sign = record ? BodySign(record) : 0, gear = record ? GearSign(record) : 0;
        int size = 0;
        if (!record || (sign == g_look_sign && gear == g_gear_sign && !InterlockedExchange(&g_look_again, 0)))
            return 0;
        look = LookOf(record, &size);
        m = look ? (BYTE *)malloc(size + 1) : NULL;
        if (m)
        {
            m[0] = sign != g_look_sign;
            memcpy(m + 1, look, size);
            WireSay(WIRE_ALL, SAY_LOOK, m, size + 1);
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
            g_gear_sign = gear;
            Log("net look sent %d%s", size, m[0] ? " anew" : "");
        }
        free(m);
        free(look);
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
    g_guess = 1;
    __try
    {
        if (PTRAT(who, 0) != GAME(0x31B4C8) || !PTRAT(who, 0x10A0))
            who = NULL;
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        who = NULL;
    }
    g_guess = 0;
    return who;
}

/* the falls of a body that is led sound by themselves: whoever lies touches the floor here (his steps: Treads). A cry, a breath, the swish of a blow are his own game's word */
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
    /* whoever has no voice (skeletons, a part of the dead) has an empty set for it, one for all, and the place written in it is 0: the first sound of the package, birds */
    if (set[0] <= 0)
        return 0;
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
    set = m->set ? SetOf(m->set) : NULL;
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

/* the sound of a step has gone out here: whose? His set of steps (+0xF00: by what he has on his feet) and one of his two channels (+0xEE8) say it */
static void Trod(const int *set, const void *channel)
{
    BYTE *me = Mine(), *level = me ? PTRAT(me, 0x10E8) : NULL, **all = level ? (BYTE **)PTRAT(level, 0x110) : NULL;
    int n = all ? (int)U32AT(level, 0x10C) : 0, i;
    for (i = 0; i < n && i < 4096; i++)
        if (all[i] && PTRAT(all[i], 0xF00) == (const BYTE *)set && (PTRAT(all[i], 0xEE8) == (const BYTE *)channel || PTRAT(all[i], 0xEF0) == (const BYTE *)channel))
        {
            DWORD *steps = StepsOf(all[i], 1);
            if (steps)
                ++*steps;
            return;
        }
}

/* and one who is led has taken one: as loud as the game makes it, by how fast he goes (+0xA74 there; that is centimetres a step of the world) */
static float Chance(void) { return rand() * (1.0f / RAND_MAX); }

static void Treads(Puppet *p, int steps)
{
    BYTE *who = p->who, *set = PTRAT(who, 0xF00), *channel;
    float fast = min(p->fast, 8.0f);
    int had = p->steps;
    p->steps = steps | 4;       /* (4 - it is known) */
    if (had == (steps | 4) || !(had & 4) || p->posed < 2 || p->fresh > 0 || !set || !PTRAT(who, 0xEE8) || !g_sound_two)
        return;
    U32AT(who, 0xEF8) = ~U32AT(who, 0xEF8) & 1;
    channel = PTRAT(who, 0xEE8 + (size_t)U32AT(who, 0xEF8) * 8);
    if (channel)
        g_sound_two((int *)set, (const float *)(who + 0xADC), F32AT(who, 0xF58) * F32AT(who, 0x994) * (0.5f + 0.5f * Chance()) * (0.0064f * fast * fast + 0.01f), (0.9f + 0.2f * Chance()) * (0.85f + 0.05f * fast), channel);
}

static void OnSoundTwo(int *set, const float *at, float loud, float pitch, void *channel)
{
    if (g_game.on && set && channel && WireMe() >= 0)
        __try
        {
            Trod(set, channel);
        }
        __except (EXCEPTION_EXECUTE_HANDLER)
        {
            Log("net fault whose step");
        }
    if (!Noise(set, at, loud, pitch))
        g_sound_two(set, at, loud, pitch, channel);
}

static int SoundsBegin(void)
{
    g_sound_at = (SoundAtFn)GAME(0xCD390);
    g_sound_kept = (SoundKeptFn)Detour(0xCD1D0, 9, (void *)OnSoundKept);
    g_sound_two = (SoundTwoFn)Detour(0xCCF60, 9, (void *)OnSoundTwo);
    if (g_sound_kept && g_sound_two)
        return 1;
    Log("net sounds off");
    return 0;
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
int NetEvery(void) { return g_every; }
int NetLag(int place) { return (int)Lag(place); }

int NetPlay(int place, double *play)
{
    const Puppet *p = &g_puppets[place];
    if (!p->used || !p->who || !p->playing)
        return 0;
    *play = p->play;
    return 1;
}

int NetShown(const BYTE *who, double *play)
{
    const Puppet *p = g_led ? PuppetOf(who) : NULL;
    if (!p || !p->playing || !p->posed || p->leaving)
        return 0;
    *play = p->play;
    return 1;
}

BYTE *NetBody(int from, int of, DWORD id)
{
    Puppet *p = of == OF_PLAYER ? ((DWORD)from < MAX_PLAYERS ? &g_puppets[from] : NULL) : from == 0 ? CreatureOf(id) : NULL;
    return p && p->used && !p->leaving ? p->who : NULL;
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
    *id = p->creature ? p->id : (DWORD)(p - g_puppets) % COMING;
    return p->leaving ? 0 : p->creature ? OF_CREATURE : OF_PLAYER;
}

void NetGiven(int from, int given) { SayTo(given ? TOLD_GIVEN : TOLD_TAKEN, WireName(from)); }

int NetSure(const BYTE *who)
{
    const Puppet *p = g_led ? PuppetOf(who) : NULL;
    return p ? !p->leaving && (!p->creature || p->known || p->record) : g_game.host;
}
BYTE *NetCounts(DWORD number)
{
    BYTE *player = PTRAT(GAME(PLAYER), 0), *level = player ? PTRAT(player, 0x10E8) : NULL, **all = level ? (BYTE **)PTRAT(level, 0x110) : NULL;
    int n = all && g_game.host ? (int)U32AT(level, 0x10C) : 0, i;
    for (i = 0; i < n; i++)
        if (all[i] && PTRAT(all[i], 0x10A0) && NumberOf(all[i]) == number && !NetLed(all[i]) && all[i] != Mine())
            return all[i];
    return NULL;
}

float NetRaised(const BYTE *who)
{
    const Puppet *p = g_led ? PuppetOf(who) : NULL;
    const Shot *s = p ? Newest(p) : NULL;
    return s && (s->state & 0x800) ? min(1.0f, max(0.0f, s->phase)) : 0;
}

void NetPrice(void)
{
    if (g_game.host)
        FallenPrice(WireMe());
    else
        WireSay(0, SAY_PRICE, "", 0);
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

/* For so many seconds nothing has come of another player who stands here. He stands like a stone meanwhile, and so does everybody whom the host counts: SEEN, and not a word of why */
int NetSilent(const BYTE *who)
{
    int i;
    if (g_led)
        for (i = 0; i < MAX_PLAYERS; i++)
            if (g_puppets[i].used && g_puppets[i].who == who)
                return (int)(Elapsed(GetTickCount(), g_puppets[i].heard) / 1000);
    return 0;
}

/* the main thread: that stands under his name */
int NetSilentWords(const BYTE *who, char *out, int size)
{
    const char *t = NetText("silent"), *at = strchr(t, '%');
    int for_ = NetSilent(who);
    if (for_ < 2 || !at)
        return 0;
    _snprintf_s(out, size, _TRUNCATE, "%.*s%d%s", (int)(at - t), t, for_, at + 1);
    return 1;
}

/* the thread of the world: a word of it, once. (When a guest does not hear the host, he hears nobody) */
static void Unheard(void)
{
    static BYTE told[MAX_PLAYERS];
    int i, host = !g_game.host && g_puppets[0].used && g_puppets[0].who && NetSilent(g_puppets[0].who) >= 2;
    for (i = 0; i < MAX_PLAYERS; i++)
    {
        int for_ = g_puppets[i].used && g_puppets[i].who ? NetSilent(g_puppets[i].who) : 0;
        if (for_ < 1)
            told[i] = 0;
        else if (for_ >= 3 && !told[i])
        {
            told[i] = 1;
            Log("net nothing has come of %d for %d s", i, for_);
            if (!i || !host)
                NetSay("quiet", WireName(i));
        }
    }
}

/* ------------------------------------------------------------------ the creatures of the host */

#define WITHERED 1              /* (whoever has been alive has none of it, one who has been raised a fifth) */
static Puppet *CreatureOf(DWORD id);
static BYTE *g_all[1000];
static int g_sorted;                    /* a guest: his own creatures have been compared with the host's */

/* one who is being made for a player, or for a creature of the host, and is not led yet. (His record is known before the game is asked for him. While «asked for, no record yet» counted as well, everybody in the level
   was such a one for that moment: the host told a guest who had just come of nobody at all, and the guest sent his own creatures away) */
static int IsMade(const BYTE *who)
{
    const BYTE *record = PTRAT(who, 0x10A0);
    int i;
    for (i = 0; i < MAX_PUPPETS; i++)
        if (g_puppets[i].used && !g_puppets[i].who && g_puppets[i].record && g_puppets[i].record == record)
            return 1;
    return 0;
}

/* Two copies may have come to a level with stories of their own: the number of a creature here is then another's there, one who lives there has long been dead here. So the host tells whoever comes who is in the
   level: those of the guest's own copy who are the same are led, the others go, and those he has not are asked for (WhoIs). Who he is: name, build, face, race — what he wears and holds the stores tell */
typedef struct { DWORD id, sign; float at[3]; BYTE dead, taken, gone, rest; } Being;      /* gone — how far he is a dead man who walks (+0x90 of the record), hundredths */
static Being *g_beings;
static int g_being_count;               /* of a guest; -1 — the host has not told yet */

static BYTE Withered(const BYTE *record)
{
    float how = F32AT(record, 0x90);
    return how > 0 && how <= 1 ? (BYTE)(how * 100 + 0.5f) : 0;
}

/* The main thread: he has been raised from the dead in the host's game by a power of the mind, and has the skin of one since (FUN_1001e29c0): here too */
static char Withers(void *data)
{
    DWORD id = (DWORD)(ULONG_PTR)data;
    Puppet *p = CreatureOf(id);
    BYTE *who = p && !p->leaving ? p->who : NULL;
    __try
    {
        if (who && PTRAT(who, 0x10A0) && Withered(PTRAT(who, 0x10A0)) < WITHERED)
        {
            ((void (*)(BYTE *))GAME(0x1E29C0))(who);
            Log("net %X is one of the dead who walk", id);
        }
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("net fault withers");
    }
    return 0;
}

void NetTellPeople(int to)
{
    int n = Everybody(g_scene, g_all, 1000), i, k = 0;
    Being *all = (Being *)calloc((size_t)n + 1, sizeof *all);
    if (!all)
        return;
    for (i = 0; i < n; i++)
    {
        BYTE *who = g_all[i], *record = PTRAT(who, 0x10A0);
        if (who == Mine() || PuppetOf(who) || !record || IsMade(who))
            continue;
        all[k].id = NumberOf(who);
        all[k].sign = BodySign(record);
        all[k].dead = !Alive(who);
        all[k].gone = Withered(record);
        memcpy(all[k++].at, who + 0x2C4, 12);
    }
    WireSay(to, SAY_PEOPLE, all, k * (int)sizeof *all);
    free(all);
    if (to != WIRE_ALL)
        Log("net %d creatures told of to %d", k, to);
}

static void Beings(const BYTE *data, int size)
{
    int n = size / (int)sizeof(Being), i;
    Being *all = size % (int)sizeof(Being) ? NULL : (Being *)calloc((size_t)n + 1, sizeof *all);
    if (!all)
        return;
    memcpy(all, data, size);
    for (i = 0; i < n; i++)
        all[i].taken = 0;
    free(g_beings);
    g_beings = all;
    g_being_count = n;
    if (!g_sorted)
        return;
    /* one the host has no more goes here too. (Till 0.9.80 the guest judged by silence: his world stood for some seconds while the level was made ready, and everybody went at once: SEEN) */
    for (i = CREATURES; i < MAX_PUPPETS; i++)
    {
        Puppet *p = &g_puppets[i];
        int k;
        if (!p->used || p->leaving || (!p->known && !p->record))
            continue;
        for (k = 0; k < n && all[k].id != p->id; k++)
            ;
        if (k == n && ++p->missed > 1)
        {
            Log("net the host has %X no more", p->id);
            Leave(p);
        }
        else if (k < n)
        {
            p->missed = 0;
            if (all[k].gone >= WITHERED && p->who && PTRAT(p->who, 0x10A0) && Withered(PTRAT(p->who, 0x10A0)) < WITHERED)
                Later(Withers, (void *)(ULONG_PTR)p->id);
        }
    }
}

/* which of the host's he is: with this number, else the nearest who looks like him; NULL — none of them */
static Being *BeingOf(const Puppet *p)
{
    DWORD sign = BodySign(PTRAT(p->who, 0x10A0)), id = NumberOf(p->who);
    BYTE dead = !Alive(p->who);
    Being *best = NULL;
    float least = 1e12f;
    int i, pass;
    for (pass = 0; pass < 2 && !best; pass++)
        for (i = 0; i < g_being_count; i++)
        {
            Being *b = &g_beings[i];
            float x = b->at[0] - F32AT(p->who, 0x2C4), y = b->at[1] - F32AT(p->who, 0x2C8), z = b->at[2] - F32AT(p->who, 0x2CC), d = x * x + y * y + z * z;
            if (b->taken || b->sign != sign || b->dead != dead || (pass == 0 && b->id != id) || (best && d >= least))
                continue;
            best = b;
            least = d;
        }
    return best;
}

static void Sort(void)
{
    static int same, gone;
    int i, fresh = 0;
    for (i = CREATURES; i < MAX_PUPPETS; i++)
    {
        Puppet *p = &g_puppets[i];
        Being *b;
        int k;
        if (!p->used || !p->who || p->record || p->known || p->leaving)
            continue;
        if (!fresh++ && !g_sorted)
            same = gone = 0;
        b = BeingOf(p);
        if (b)
            b->taken = 1;
        for (k = CREATURES; k < MAX_PUPPETS && b; k++)
            if (g_puppets[k].used && g_puppets[k].id == b->id && (g_puppets[k].record || g_puppets[k].look || g_puppets[k].known))
                b = NULL;               /* there is one made after the host's word already */
        p->known = 1;
        if (!b)
        {
            gone++;
            Leave(p);
            continue;
        }
        p->id = b->id;
        same++;
    }
    g_sorted = 1;
    if (fresh)
        Log("net of the level's own creatures %d are the host's, %d go; the host has %d", same, gone, g_being_count);
}

/* a guest: everybody of the level who is no player is the host's, and stands till the host tells of him */
static void TakeCreatures(BYTE *scene)
{
    int n = Everybody(scene, g_all, 1000), i, k = CREATURES, taken = 0;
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
        p->heard = GetTickCount();
        p->used = 1;
        if (!LeadHim(p, who))
            memset(p, 0, sizeof *p);
        else
            taken++;
    }
    if (taken)
        Log("net %d creatures wait for the host", taken);
    if (g_being_count >= 0)
        Sort();
}

static struct { DWORD id, sent; float was[6]; DWORD state; } g_sent[1024];

/* The host: snapshots of the creatures, those near a guest oftener, one who lies or stands still once a second. Not all of them at one step: who was left out is the first at the next (till 0.9.80 it was always
   those at the end of the list who were) */
#define SHOTS_AT_ONCE (2 * SHOT_PACKET)
static void TellCreatures(BYTE *scene, DWORD now)
{
    static BYTE packet[SHOT_PACKET];
    static Shot s;
    static BYTE bytes[SHOT_MOST];
    static DWORD next;
    int n = Everybody(scene, g_all, 1000), i, j, k, have = 0, sent = 0, from = 0;
    for (i = 0; i < n; i++)
        if (next && PTRAT(g_all[i], 0x10A0) && NumberOf(g_all[i]) == next)
            from = i;
    next = 0;
    for (j = 0; j < n; j++)
    {
        BYTE *who = g_all[(from + j) % n], *end;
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
        wait = still ? 1000 : (DWORD)(g_every * 12 * (near_ < 2500.0f * 2500 ? 1 : near_ < 5000.0f * 5000 ? 2 : 6));
        if (g_sent[slot].id && now - g_sent[slot].sent + 2 < wait)
            continue;
        if (sent > SHOTS_AT_ONCE)
        {
            next = id;
            break;
        }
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
        sent += 5 + size;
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
   seconds after the level began, with two games starting on one computer): it is asked for only when all of those are there and have been compared, else there would be two of it */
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
    if (WorkerDresses())
        g_unknown[i].since = now;
    if (((id & 0x80000000) && (!g_sorted || now - g_unknown[i].since < 1500)) || (g_unknown[i].asked && Elapsed(now, g_unknown[i].asked) < 3000))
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
static Way g_host_goes;             /* where the host is on his way to; locale 0 - he is where he has said he is */

/* They come together: whoever was in a level with this player as he left it is waited for at the other end. The world stands till all of them are there - the thread that steps it hears nobody meanwhile, so the wire's
   thread itself notes who is where. Whoever has said since that he is elsewhere is not on his way here; whoever says nothing is still reading the level, and a weak computer needs a minute and more for that
   (till 0.9.84 it had half a minute). One whose game does not answer at all is gone after 15 seconds (eck_wire.c) */
#define WAIT_FOR 120000
static volatile LONG g_is_in[MAX_PLAYERS], g_named[MAX_PLAYERS];     /* the level he has named last; how often he has named one */
static LONG g_named_then[MAX_PLAYERS];                               /* ... as this player left */
static volatile LONG g_with, g_waits;       /* a bit for each: who is to come along; who is waited for */
static DWORD g_waits_since;

static void Noted(int type, int from, const BYTE *data, int size)
{
    LONG where = 0;
    if (from < 0 || from >= MAX_PLAYERS)
        return;
    if (type == SAY_WHERE && size == 8)
        memcpy(&where, data, 4);
    if ((type == SAY_WHERE && size == 8) || type == NEWS_GONE || type == NEWS_CAME)
        InterlockedExchange(&g_is_in[from], where);
    if (type == SAY_WHERE && size == 8)
    {
        InterlockedIncrement(&g_named[from]);
        /* Whoever leaves a level last goes on sending where he is for most of a second, and whoever has gone before him hears nobody till the next one begins. SEEN: the host had a friend's body made in the new level
           where the friend had stood in the old one; it was there already as the friend came in at the same place as the host, and both were thrown down */
        WireShotsOff(from);
    }
}

static int OnHisWay(int who)
{
    return who != WireMe() && WireHere(who) && g_is_in[who] != *(int *)GAME(LOCALE) && g_named[who] == g_named_then[who];
}

/* the main thread, every picture: 1 — somebody is still on his way */
static int Waits(void)
{
    LONG of = g_waits;
    int i, left = 0;
    if (!of)
        return 0;
    for (i = 0; i < MAX_PLAYERS; i++)
        if ((of >> i & 1) && OnHisWay(i))
            left |= 1 << i;
    if (left && Elapsed(GetTickCount(), g_waits_since) < WAIT_FOR)
        return 1;
    Log("net %s after %u ms", left ? "waits no longer" : "all are here", Elapsed(GetTickCount(), g_waits_since));
    InterlockedCompareExchange(&g_waits, 0, of);
    return 0;
}

int NetWaits(char *out, int size)
{
    const char *t = NetText("wait"), *at = strchr(t, '%');
    char names[MAX_PLAYERS * (NAME + 2)] = "";
    LONG of = g_waits;
    int i;
    if (!of || !NetOn())
        return 0;
    for (i = 0; i < MAX_PLAYERS; i++)
        if ((of >> i & 1) && OnHisWay(i))
        {
            if (names[0])
                strcat_s(names, sizeof names, ", ");
            strcat_s(names, sizeof names, WireName(i));
        }
    if (!names[0] || !t[0])
        return 0;
    if (at)
        _snprintf_s(out, size, _TRUNCATE, "%.*s%s%s", (int)(at - t), t, names, at + 1);
    else
        _snprintf_s(out, size, _TRUNCATE, "%s", t);
    return 1;
}

static int Friends(void)
{
    int i;
    for (i = 0; i < MAX_PLAYERS; i++)
        if (i != WireMe() && WireHere(i))
            return 1;
    return 0;
}

/* 1 — he is in this player's level. What he has said last counts from the moment it is on the wire: what the others say is heard a second after a level has begun, and later on a slow computer. SEEN: a guest went on into
   the next level right after he had come; as far as he knew the host was still in the one before; he asked nobody, went alone, and waited two minutes there for a host who knew nothing of it. And a host who was asked
   in that first second thought the same of the guest, and stayed */
static int IsWithMe(int who)
{
    int here = *(int *)GAME(LOCALE);
    return WireHere(who) && (g_others[who].locale == here || g_is_in[who] == here);
}

/* the main thread, in the place of the game's: way — the level, the gate, marks */
static char OnTravel(DWORD *way)
{
    int i, with, told = 0;
    char went;
    if (way && *(volatile DWORD *)GAME(IN_LEVEL) && WireMe() >= 0 && Friends())
    {
        Way w;
        w.locale = (int)way[0];
        w.gate = (int)way[1];
        w.who = g_led_away ? g_way.who : WireMe();
        for (i = 0, with = 0; i < MAX_PLAYERS; i++)
            if (i != WireMe() && WireHere(i) && (g_is_in[i] == *(int *)GAME(LOCALE) || (g_led_away && (i == 0 || i == g_way.who))))
                with |= 1 << i;
        for (i = 0; i < MAX_PLAYERS; i++)
            g_named_then[i] = g_named[i];
        if (g_game.host)
        {
            WireSay(WIRE_ALL, SAY_GO, &w, sizeof w);
            told = 1;
        }
        /* (the host may be on his way here still: he hears it when he has come. SEEN in a check: a guest who was there sooner went on alone, was led back to the host five seconds later, and nobody went on) */
        else if (!g_led_away && WireHere(0) && (IsWithMe(0) || g_host_goes.locale == *(int *)GAME(LOCALE)))
        {
            WireSay(0, SAY_GO, &w, sizeof w);
            ((void (*)(void *))GAME(0xEDD0))(way);
            Log("net asks to go to %d", w.locale);
            return 0;
        }
        Log("net goes to %d gate %d, with %X", w.locale, w.gate, with);
        InterlockedExchange(&g_with, with);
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
    went = g_travel(way);
    /* (he goes in that very call. Should the game not find such a level, he is where he was, and nobody is to wait for him elsewhere) */
    if (told && *(volatile DWORD *)GAME(IN_LEVEL))
    {
        Log("net the way leads nowhere");
        Where_(WIRE_ALL);
    }
    return went;
}

/* the others go to another level, and this player is to go with them */
int NetGoes(void) { return g_way_since && GetTickCount() - g_way_since > 300; }

/* the main thread: whoever lies without feeling comes to himself first (eck_fallen.c lets him, as soon as there is a way); out of another's body as the game itself does it at a way out */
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
            else if (!(U32AT(me, 0xDF4) & 0x800))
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

/* A guest whose host is in another level, and nothing takes him there. Where the host is on his way to counts before where he was: his computer may need a minute for the level, and whoever has come there sooner
   stays. SEEN on a slow one: the guest had waited his half minute, was led back to the level both had left, and as he went the host came */
static void Apart(void)
{
    DWORD now = GetTickCount();
    int locale = g_host_goes.locale ? g_host_goes.locale : g_others[0].locale;
    if (g_game.host || WireMe() < 1 || !WireHere(0) || !locale || locale == *(int *)GAME(LOCALE) || g_way_since)
        g_apart = 0;
    else if (!g_apart)
        g_apart = now | 1;
    else if ((int)(now - g_apart) > 5000)
    {
        Way w;
        w.locale = locale;
        w.gate = g_host_goes.locale ? g_host_goes.gate : g_others[0].gate;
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
        SheetsGone(from);
        PowersLeft(from);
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
        /* (whoever dragged this one where he lay does so no more: the ties would hold him to that place after he has got up) */
        FallenAlone();
        /* (should he come back while this one is still here, their creatures are compared anew, as when one comes in) */
        g_being_count = -1;
        g_sorted = 0;
        TimeAlone();
        g_host_goes.locale = 0;
        for (from = 0; from < MAX_PLAYERS; from++)
        {
            g_others[from].locale = 0;
            ThingsGone(from);
            SheetsGone(from);
            PowersLeft(from);
        }
        break;
    case SAY_LOOK:
        if (m->size > MOST_LOOK + 1 || m->size < 9)
            break;
        if (!g_others[from].look || m->data[0])
            g_others[from].changed = 1;
        free(g_others[from].look);
        g_others[from].look = (BYTE *)malloc(m->size - 1);
        g_others[from].look_size = g_others[from].look ? m->size - 1 : 0;
        if (g_others[from].look)
            memcpy(g_others[from].look, m->data + 1, m->size - 1);
        Log("net look of %d: %d%s", from, m->size - 1, m->data[0] ? " anew" : "");
        break;
    case SAY_WHERE:
        if (m->size == 8)
        {
            memcpy(&g_others[from].locale, m->data, 4);
            memcpy(&g_others[from].gate, m->data + 4, 4);
            if (!from)
            {
                g_host_goes.locale = 0;
                /* (he was to go, and has not gone: OnTravel) */
                if (g_others[0].locale == *(int *)GAME(LOCALE))
                    g_way_since = 0;
            }
            if (g_others[from].locale != *(int *)GAME(LOCALE))
            {
                ThingsGone(from);
                SheetsGone(from);
                PowersLeft(from);
            }
            else
            {
                RolesAgain();
                PowersAgain();
            }
            if (g_others[from].locale == *(int *)GAME(LOCALE) && g_game.host)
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
            p->heard = GetTickCount();
            p->used = 1;            /* he is made when the next snapshot says where */
            Log("net a new one: %X", id);
        }
        break;
    case SAY_PEOPLE:
        if (from == 0 && !g_game.host && g_others[0].locale == *(int *)GAME(LOCALE))
        {
            Beings(m->data, m->size);
            g_taken = 0;
        }
        break;
    case SAY_PRICE:
        if (g_game.host)
            FallenPrice(from);
        break;
    case SAY_GO:
        if (m->size != sizeof(Way) || (from && !g_game.host))
            break;
        if (!from)
            memcpy(&g_host_goes, m->data, sizeof g_host_goes);
        if (IsWithMe(from))
            Go((const Way *)m->data);
        break;
    case SAY_CAST:
    case SAY_ENDS:
    case SAY_RUNS:
        if (g_others[from].locale == *(int *)GAME(LOCALE))
            PowersHeard(from, m->type, m->data, m->size);
        break;
    case SAY_SHEET:
        SheetHeard(from, m->data, m->size);
        break;
    case SAY_ALARM:
        AlarmHeard(from, m->data, m->size);
        break;
    case SAY_USED:
        UsesHeard(from, m->data, m->size);
        break;
    case SAY_TIES:
    case SAY_MEET:
    case SAY_WORDS:
        RolesHeard(from, m->type, m->data, m->size);
        break;
    default:
        ThingsHeard(from, m->type, m->data, m->size);
    }
}

/* One who has been asked for has not come to be: the game has dropped the wish, or has taken him out of the level at once. SEEN: the host's game waited for a friend's body for good, he was not there for it («the other
   player vanishes at the next level», the user's point 105). He is asked for once more: a player with the next snapshot, a creature by its number. (Whoever comes after all belongs to nobody: Strays) */
#define OVERDUE 12000
static BYTE *g_dropped[16];
static int g_dropped_next;

static void Overdue(Puppet *p)
{
    int i = (int)(p - g_puppets);
    if (p->who || p->leaving || !p->asked || Elapsed(SIM_NOW(), p->asked) < OVERDUE || !WorkerIdle())
        return;
    Log("net body %X has not come in %u ms, its record=%d: once more", p->id, SIM_NOW() - p->asked, p->record != NULL);
    if (p->record)
        g_dropped[g_dropped_next++ & 15] = p->record;
    if (i < CREATURES)
        g_others[i % COMING].changed = 1;
    Forget(p);
}

/* one whose wish had been given up, and who has come after all: he goes */
static void Strays(void)
{
    int i;
    for (i = 0; i < 16; i++)
    {
        BYTE *who = g_dropped[i] ? PersonOf(g_scene, g_dropped[i]) : NULL;
        if (who && !(U32AT(who, 8) & 0x80000))
        {
            Puppet p;
            memset(&p, 0, sizeof p);
            p.who = who;
            p.record = g_dropped[i];
            g_dropped[i] = NULL;
            Log("net one who was given up has come: he goes");
            TakeAway(&p);
        }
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
        if ((WireMe() > 0 ? !g_settled : SIM_NOW() - g_arrived < 4000) && (x * x + z * z < 130 * 130 || (from == 0 && x * x + z * z > 2500.0f * 2500)))
        {
            /* everybody comes in at one place, and one who comes later is taken to the host. (The host steps aside too when somebody stands there already: whoever has come in with him has done so before he is seen) */
            int apart = x * x + z * z > 130 * 130, put;
            float there[3];
            there[0] = s->place[0];
            there[1] = apart ? s->place[1] + s->feet[1] : F32AT(me, 0xAE0);
            there[2] = s->place[2];
            put = StandBeside(me, there, 150, WireMe() * 3);
            /* (one whose body has given way as he came in is beneath the floor the other stands on: SEEN, no place was found for him, and he fell out of the level) */
            if (!put && !apart && fabsf(s->feet[1]) < 160)
            {
                there[1] = s->place[1] + s->feet[1];
                put = 2 * StandBeside(me, there, 150, WireMe() * 3);
            }
            g_aside = SIM_NOW();
            Log("net steps %s: %d", apart ? "to the host" : "aside", put);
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
        if (what == OF_SHEET)
        {
            n = SheetShot(from, id, p + 5, (int)(end - p) - 5);
            if (!n)
                return;
            p += 5 + n;
            continue;
        }
        if (what == OF_HAND)
        {
            n = FallenHeard(from, id, p + 5, (int)(end - p) - 5);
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
        {
            Came(from, s.time);
            Other(from, &s);
        }
        else if (what == OF_CREATURE && from == 0 && !g_game.host && g_settled && g_sorted && g_others[0].locale == *(int *)GAME(LOCALE))
        {
            Puppet *c = CreatureOf(id);
            if (!c)
                WhoIs(id);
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

/* nothing is left of the game together that has been: the next one begins as the first did */
static void Fresh(void)
{
    int i;
    for (i = 0; i < MAX_PLAYERS; i++)
        free(g_others[i].look);
    memset(g_others, 0, sizeof g_others);
    memset(g_sent, 0, sizeof g_sent);
    memset(g_unknown, 0, sizeof g_unknown);
    g_look_sign = g_gear_sign = g_look_asked = 0;
    g_look_again = 0;
    g_tempo_of = -1;
    g_was_in = g_no_said = g_kept = g_settled = g_led_away = 0;
    g_way_since = g_apart = g_lost = g_taken = 0;
    g_with = g_waits = 0;
    g_host_goes.locale = 0;
    g_being_count = -1;
    g_sorted = 0;
    memset(g_lag, 0, sizeof g_lag);
    g_no[0] = 0;
}

/* the thread of the world: the game together has been ended while the level goes on. Whoever was here for the network goes, the creatures think for themselves */
static void Over(void)
{
    int i;
    FallenAlone();
    for (i = 0; i < MAX_PLAYERS; i++)
    {
        ThingsGone(i);
        SheetsGone(i);
        if (g_puppets[i].used && g_puppets[i].who)
            Leave(&g_puppets[i]);
        if (g_puppets[COMING + i].used && g_puppets[COMING + i].who)
            Leave(&g_puppets[COMING + i]);
    }
    for (i = CREATURES; i < MAX_PUPPETS; i++)
        if (g_puppets[i].used)
            Free(&g_puppets[i]);
    ThingsLevel(NULL);
    SheetsLevel();
    UsesLevel(NULL);
    RolesLevel();
    PowersAlone();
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
        /* He has seen everybody who is here, or somebody is silent. Nobody shows himself before he has settled, so of two guests who come in together the one whose place in the game comes first waits for the other no
           longer than one who has been here for long would need to be seen, and the other steps aside from him. (Till 0.9.84 they waited for one another, four seconds at every door) */
        for (i = 0; i < MAX_PLAYERS; i++)
            if (WireMe() > 0 && i != WireMe() && WireHere(i) && !g_others[i].seen && (g_others[i].locale == *(int *)GAME(LOCALE) || !g_others[i].locale) && now - g_arrived < (i < WireMe() ? 4000u : 1800u))
                return;
        g_settled = 1;
        g_taken = 0;
    }
    Unheard();
    FallenStep(Mine(), g_scene, now);
    ThingsStep(now);
    SheetsStep(now);
    RolesStep(g_scene, now);
    PowersStep(now);
    if (g_game.host)
    {
        static DWORD listed;
        TellCreatures(g_scene, now);
        if (now - listed >= 5000)
        {
            listed = now;
            NetTellPeople(WIRE_ALL);
        }
    }
    else if (g_others[0].locale == *(int *)GAME(LOCALE))
    {
        if (now - g_taken >= 1000)
        {
            g_taken = now;
            TakeCreatures(g_scene);
        }
    }
    if (now - g_ways >= (g_game.tell ? 2000u : 60000u))
    {
        /* (a player's own log has it once a minute: whoever is told of a bad game together sees there whether it was the way) */
        int led = 0;
        g_ways = now;
        for (i = CREATURES; i < MAX_PUPPETS; i++)
            led += g_puppets[i].used && g_puppets[i].who;
        for (i = 0; i < MAX_PLAYERS; i++)
            if (g_lag[i].begun && WireHere(i))
                Log("net way of %d: trip %d ms, shown %d ms later, %d of %d lost; level %d, %s, led here %d", i, WireTrip(i), (int)g_lag[i].delay, g_lag[i].lost_all, g_lag[i].came_all + g_lag[i].lost_all,
                    g_others[i].locale, g_puppets[i].who ? "is seen" : "is not seen", led);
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
    /* (the parts of one who has just been put somewhere are there after a step: till then his snapshot would have the place where all come in, and the host stands there) */
    if (++step % g_every == 0 && now - g_aside > 30 && ReadBody(Mine(), &s))
    {
        DWORD id = (DWORD)WireMe();
        bytes[0] = OF_PLAYER;
        memcpy(bytes + 1, &id, 4);
        i = 5 + Pack(&s, bytes + 5);
        WireShot(bytes, i + FallenShot(bytes + i));
    }
}

/* ------------------------------------------------------------------ before each step of the world */

/* somebody else plays in this level */
static int Others(void)
{
    int i;
    for (i = 0; i < MAX_PLAYERS; i++)
        if (i != WireMe() && WireHere(i) && g_others[i].locale == *(int *)GAME(LOCALE))
            return 1;
    return 0;
}

/* after a fault of a step: whoever is led and still stands in the world stays led, the others are found again before the host tells of them */
static void Anew(void)
{
    __try
    {
        BYTE *player = PTRAT(GAME(PLAYER), 0), *level = player ? PTRAT(player, 0x10E8) : NULL, **all = level ? (BYTE **)PTRAT(level, 0x110) : NULL;
        int n = all ? (int)U32AT(level, 0x10C) : 0, i, k, lost = 0;
        for (i = 0; i < MAX_PUPPETS; i++)
            if (g_puppets[i].used && g_puppets[i].who)
            {
                for (k = 0; k < n && all[k] != g_puppets[i].who; k++)
                    ;
                if (k == n)
                {
                    memset(&g_puppets[i], 0, sizeof g_puppets[i]);
                    lost++;
                }
            }
        Remember();
        if (lost)
            Log("net goes on, %d bodies are no more", lost);
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        g_led = 0;
        memset(g_puppets, 0, MAX_PUPPETS * sizeof *g_puppets);
        memset(g_find, 0, sizeof g_find);
    }
    g_taken = 0;
}

/* All that is known of a level, anew for this one; NULL — there is none. Whoever was led in the old one is gone with it */
static void Begins_(BYTE *scene, DWORD began)
{
    int i;
    for (i = 0; i < MAX_PUPPETS; i++)
        if (g_puppets[i].used)
            Forget(&g_puppets[i]);
    g_scene = scene;
    g_arrived = began;
    g_settled = 0;
    for (i = 0; i < MAX_PLAYERS; i++)
    {
        g_others[i].seen = 0;
        g_others[i].changed = 1;            /* whoever was led has gone with the old level */
    }
    g_being_count = -1;
    g_sorted = 0;
    g_taken = 0;
    memset(g_unknown, 0, sizeof g_unknown);
    memset(g_dropped, 0, sizeof g_dropped);
    memset(g_walkers, 0, sizeof g_walkers);
    AwakeLevel();
    FallenLevel(scene ? Mine() : NULL, began);
    RolesLevel();
    PowersLevel();
    ThingsLevel(scene);
    SheetsLevel();
    UsesLevel(scene);
}

/* The main thread, while a level is about to be taken apart and its world stands (eck_mend.c). What has been heard by now is still done; then (last) there is nobody and nothing of it any more, and whatever goes on
   waiting for the main thread finds no level and ends. Till 0.9.84 the old one was forgotten in the first step of the next, and what was still to be done with it was done in the pictures before that step, with bodies
   that were no more. SEEN on a slow computer: a guest's rows of things were counted in the record of somebody who had gone with the level before */
static int g_held;                      /* the number of pauses is this module's */
static int g_broken;                    /* the hooks have not been whole: nothing of it runs */
void NetLevelGoes(int last)
{
    if (!g_puppets || g_broken)
        return;
    if (last)
        __try
        {
            Begins_(NULL, SIM_NOW());
            g_held = 0;
        }
        __except (EXCEPTION_EXECUTE_HANDLER)
        {
            Log("net fault the level goes");
        }
    LaterAll();
}

static char Tick(void *data)
{
    WireHolds(1);
    __try
    {
        BYTE *player = PTRAT(GAME(PLAYER), 0), *scene = player ? SceneOf(player) : NULL;
        static DWORD began, was, strays;
        DWORD level = LevelNow(scene);
        int i;
        (void)data;
        LaterWatch();
        if (scene && *(volatile DWORD *)GAME(IN_LEVEL))
            ZonesMend(scene);
        if (scene != g_scene || level != was)
        {
            was = level;
            began = SIM_NOW();
            Begins_(scene, began);
            if (g_game.on && scene)
            {
                Where_(WIRE_ALL);
                g_waits_since = GetTickCount();
                InterlockedExchange(&g_waits, InterlockedExchange(&g_with, 0));
            }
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
            AwakeStep(scene, NetOn() && Others());
            if (SIM_NOW() - strays > 1000)
            {
                strays = SIM_NOW();
                Strays();
            }
            for (i = 0; i < MAX_PUPPETS; i++)
                if (g_puppets[i].used && !g_puppets[i].who && g_puppets[i].asked && !g_puppets[i].leaving)
                {
                    Lead(&g_puppets[i]);
                    Overdue(&g_puppets[i]);
                }
                else if (g_puppets[i].used && g_puppets[i].posed && !g_puppets[i].leaving)
                    Armed(g_puppets[i].who);
                else if (g_puppets[i].leaving > 1)
                    g_puppets[i].leaving--;
                else if (g_puppets[i].leaving && LeavesNow() && !AwakeTurns(g_puppets[i].who) && (!g_puppets[i].who || (StoresNotSeen(g_puppets[i].unseen) && !PowersKeep(g_puppets[i].who))))
                    TakeAway(&g_puppets[i]);
        }
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        static int faults;
        if (++faults <= 20 || !(faults % 1000))
            Log("net fault tick, no. %d", faults);
        Anew();
    }
    WireHolds(0);
    ((QueueFn)GAME(0x1A890))(GAME(SIM_QUEUE), Tick, NULL);
    return 0;
}

/* The main thread: a game together that was begun out of the menu ends when its player is back there, or when a guest has had no host for so long. (Till 0.9.84 it was a minute. A host whose game has fallen
   starts it, opens it to the others and reads his level: that takes one longer than a minute) */
#define LOOKS_FOR 300000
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
    if (g_lost && state != 1 && (int)(GetTickCount() - g_lost) > LOOKS_FOR)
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
        else if (m->type == SAY_GO && !m->from && m->size == sizeof g_host_goes)
            memcpy(&g_host_goes, m->data, sizeof g_host_goes);
        free(m);
    }
    while (WireShotHear(&from, bytes, sizeof bytes) > 0)
        ;
}

/* what stops the world for one who plays alone: the menu of the level, when it is shown (0x4F0170: +0x79), and the black after a defeat (0x4F0690: 2) */
static int Paused(void)
{
    const BYTE *menu = PTRAT(GAME(0x4F0170), 0);
    return (menu && menu[0x79]) + (U32AT(GAME(0x4F0690), 0) == 2);
}

/* A game together does not stand still: the menu of one of them (0x499860 — how many ask for a pause) stops nobody's world, his own neither; only while the others are waited for all of it stands. While a level goes
   away and another comes the game waits as it always does.
   The number is this module's as long as they play together. Till 0.9.84 it was kept in mind how many pauses had been taken away, to give them back afterwards. But the game takes back its own only «if there is any»
   (the picture of loading, 0x127B00), and it had none left: with every level one stayed behind. SEEN: the host was gone, a guest was alone in his level, and his world stood still for good */
static char Goes(void *data)
{
    volatile int *asked = (volatile int *)GAME(0x499860);
    int i, together = 0, here = *(volatile DWORD *)GAME(IN_LEVEL) == 3 && !LevelGoes();
    (void)data;
    Ends();
    Aside();
    for (i = 0; i < MAX_PLAYERS; i++)
        together |= i != WireMe() && WireHere(i);
    if (together && g_scene && here)
    {
        *asked = Waits();
        g_held = 1;
        ThingsSeen();
    }
    else if (!together)
    {
        /* (in the middle of a way between levels the number is the game's: it sets its pause itself and takes it back as the next one is whole) */
        if (g_held && here)
        {
            *asked = Paused();
            Log("net alone again, pauses %d", *asked);
        }
        g_held = 0;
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
    int any = 0, menu = 0, every = 3, delay = 90;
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
        else if (sscanf_s(line, "content %x", &g_game.content) == 1 || sscanf_s(line, "shots %d %d", &every, &delay) == 2 || sscanf_s(line, "tell %d", &g_game.tell) == 1)
            ;
    }
    if (every < 1 || every > 50 || delay < 0 || delay > 1000)
    {
        every = 3;
        delay = 90;
    }
    g_every = every;
    g_first_delay = delay;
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

/* What of the game's a game together leads away; 1 — it is done. Everything of it or nothing: two games of which one part does not go round are two games that fall apart (SEEN: 0.9.79 and 0.9.80 had
   no things, no chests and no doors in common, and said so only in the log) */
int NetBroken(void) { return g_broken; }

static int Hooks(void)
{
    static int done;
    int whole;
    if (done)
        return done > 0;
    done = -1;
    g_wanted = 1;
    if ((g_puppets = (Puppet *)calloc(MAX_PUPPETS, sizeof *g_puppets)) == NULL || !MotionsStart(g_of_image, g_of_dir) || !QueuesReady())
    {
        g_wanted = 0;
        g_broken = 1;
        Log("net off part=bodies");
        return 0;
    }
    LaterBegin();
    whole = SoundsBegin();
    if (g_game.on || g_offered)
    {
        whole &= ThingsBegin(g_of_image);
        WireNote(Noted);
        whole &= AwakeBegin(g_of_image);
        whole &= FallenBegin(g_of_image);
        whole &= RolesBegin(g_of_image);
        whole &= PowersBegin(g_of_image);
        whole &= AlarmBegin(g_of_image);
        whole &= SheetsBegin(g_of_image);
        whole &= UsesBegin(g_of_image);
        g_travel = (TravelFn)Detour(0x1250E0, 10, (void *)OnTravel);
        if (!g_travel)
            Log("net travel off");
        whole &= g_travel != NULL;
    }
    if (!whole)
    {
        g_wanted = 0;
        g_broken = 1;
        Log("net off part=missing");
        return 0;
    }
    ((QueueFn)GAME(0x1A890))(GAME(SIM_QUEUE), Tick, NULL);
    if (g_game.on || g_offered)
        ((QueueFn)GAME(0x1A890))(GAME(MAIN_QUEUE), Goes, NULL);
    Log("net whole, detours %d of %d", Detours(), MOST_DETOURS);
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
        RolesAlone(g_of_image);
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
