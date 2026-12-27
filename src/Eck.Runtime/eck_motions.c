/*
 * Movements of a project's own (0.9.63): a clip made in Blender or taken from Mixamo played by a character of the game — a kick of one who stands, a jump
 * to his feet of one who was knocked down. The blocks of an ability begin them (eck_abilities.c, OP_FILM) and are told whom the limb that strikes
 * has touched.
 *
 * The game moves a body by muscles: every step of the world (83 a second) it reads a sequence of its own, pulls the eighteen parts of the body to it and lets
 * them fall when the balance is lost. A jump from the back or a spinning kick cannot be done by those muscles, so while a clip plays the parts
 * are put where the clip has them, and everything else of the physics stays: they push who and what they meet, a wall stops them, the thing in the
 * hand hangs on the hand. The clip begins from the pose the body is in and is let go into the game's own blend (the snapshot of the pose the
 * game takes when somebody rises), so neither end is seen.
 *
 * What it changes in the game's memory: five pointers in the two tables of virtual functions of characters' bodies (0x31B4C8 — the character himself, 0x31B688
 * — the other parts): the step of a character, how a part moves, how the joints hold. For everybody who plays no clip they go straight on to the game's.
 * Nothing without the file eck_motions.bin next to the exe, nothing on another build (the places are compared first).
 *
 * The research: research/evidence/own_motions_report.md.
 */
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include "eck_game.h"
#include "eck_turns.h"
#include "eck_moves.h"

#define BONES 18
#define FRAME (3 + BONES * 4)
#define MAX_CLIPS 128
#define MAX_FILMS 32
#define MAX_MET 8
#define MAX_TOLD 16
#define MAX_STRIKES 4
#define MAX_GUARDS 32
#define FILE_MAGIC 0x324F4D45u /* EMO2 */
#define STEPS 83.3f            /* of the world a second */
#define SWISH_GROWS 0.12f
#define HANDS_SLOT 36          /* one of the sequences of the hands: the game takes him for busy with them (state 0x20) */

static const Site Places[] = {
    {"Integrate", 0x151580, 24, "53 57 56 48 8D A4 24 60 FF FF FF 66 0F 7F 74 24 70 66 44 0F 7F 84 24 80"},
    {"Step", 0x169200, 24, "55 48 89 E5 48 8D A4 24 F0 FE FF FF 48 89 9D 20 FF FF FF 48 89 BD 28 FF"},
    {"Solve", 0x15DA80, 24, "55 48 89 E5 48 8D A4 24 A0 FE FF FF 48 89 9D D0 FE FF FF 48 89 BD D8 FE"},
    {"Joints", 0x89D80, 24, "53 57 56 41 54 41 55 41 56 41 57 48 8D A4 24 40 FF FF FF 66 0F 7F B4 24"},
    {"Follow", 0x162740, 24, "53 48 8D 64 24 A0 66 0F 7F 74 24 40 66 44 0F 7F 44 24 50 48 89 CB 0F 28"},
    {"Motion", 0x179E40, 24, "53 57 56 41 54 48 8D 64 24 D8 48 89 CB 89 D6 44 89 C7 48 83 BB 30 12 00"},
    {"MotionEnd", 0x179DE0, 24, "53 48 8D 64 24 E0 48 89 CB 31 D2 48 C7 83 30 12 00 00 00 00 00 00 48 89"},
    {"Slot", 0x179EE0, 24, "53 57 56 48 8D 64 24 E0 48 89 CB 89 D6 44 89 C7 3B B3 B8 09 00 00 75 0C"},
    {"Blows", 0x1592D0, 24, "53 56 48 8D 64 24 D8 48 89 CB 89 D6 83 BB 18 0C 00 00 00 76 13 48 89 D9"},
    {"Below", 0x150880, 24, "55 48 89 E5 48 8D A4 24 A0 FE FF FF 48 89 9D D8 FE FF FF 48 89 BD E0 FE"},
    {"Shares", 0x1CAF0, 24, "66 0F 7F 74 24 E8 66 0F 7F 7C 24 D8 66 44 0F 7F 44 24 C8 F3 0F 7E 22 F3"},
    {"Snapshot", 0x1794F0, 24, "53 57 56 41 54 41 55 48 8D 64 24 80 48 89 CB 8B 83 10 09 00 00 67 8D 70"},
    {"Reckons", 0x1660A0, 24, "53 57 56 48 8D 64 24 E0 48 89 CB 8B 05 77 5E 1B 00 89 83 90 09 00 00 8B"},
};

typedef void (*PartFn)(BYTE *part, int step);
typedef void (*StepFn)(BYTE *who);
typedef void (*BlowsFn)(BYTE *who, int step);

/* the pointers of the tables that become ours */
static const struct { DWORD at, was; } Pointers[] = {
    {0x31B620, 0x169200}, {0x31B5A0, 0x151580}, {0x31B760, 0x151580}, {0x31B630, 0x15DA80}, {0x31B7F0, 0x15DA80}, {0x31B5A8, 0x1592D0},
};

/* how a clip begins and ends and what it is for: he lies when it begins; he lies when it ends too; he comes to his foe by steps, also aside, and does not turn for it; kicks that go high pass over
   him; left stands for right in it */
enum { CLIP_LIES = 1, CLIP_DOWN = 2, CLIP_ASIDE = 4, CLIP_EVADES = 8, CLIP_MIRRORED = 16 };

/* what a blow does to the one it meets besides what the blocks of the ability do (Eck.Core StrikeFells): as the kit has had it — a leg on the head fells; nothing; he reels, a weak one goes down; down
   he goes; his legs are swept from under him */
enum { FELLS_USUAL, FELLS_NEVER, FELLS_REELS, FELLS_ALWAYS, FELLS_SWEEPS };

typedef struct
{
    int bone, from, to;     /* the bone that strikes (1…18; 0 — none) and the frames it strikes in */
    int fells;
    float moment, reach, high;   /* of the limb that strikes, when it goes by before him: the frame, how far from where he stood, how high */
    float power;            /* so much of the strength of the blocks it has */
} Strike;

typedef struct
{
    DWORD id;
    int frames, flags, strikes;
    float fps, leg;         /* how long the leg is the clip was fitted to, centimetres */
    float turn;             /* how much he has turned at the end, radians */
    Strike strike[MAX_STRIKES];
    const float *data;      /* a frame: the place of the pelvis (his right -X, up +Y, forward +Z), eighteen rotations of the bones' own axes, xyzw */
} Clip;

typedef struct
{
    LONG order;             /* 0 — the place is free */
    BYTE *who, *part[BONES];
    int parent[BONES];
    Clip *clip;
    DWORD last;
    float time, real, speed, in;
    float origin[3], yaw, scale, roll, slide[3];
    /* a blow that has met somebody (0.9.68): from then on the limb is not carried by the clip but flies by itself — it is stopped as a leg is, and he is thrown by what a leg weighs, not by a
       clip that nothing stops; the rest of the body gives a little, sways back and goes on with the clip. hit — how long ago, seconds, below 0 — not yet; back — the way he is thrown
       himself, cm a second; sway — round what level line he leans, foot — round what place */
    float hit, back[3], sway[3], foot[3];
    int now;                /* which of its blows is on its way (0.9.77: a series has several) */
    int landed;             /* that one has met somebody */
    int limb;               /* the bone of the one that has, last: it is the limb that is let go */
    int warned;             /* the foe has been told that a leg flies at him */
    int real_limb;          /* the limb has its own weight now */
    BYTE *foe;              /* whom the blow is for: he steps nearer or back for it, turns to him, the limb goes at his height */
    float nearer, aside, beside, lift, weight[BONES];
    /* where exactly (0.9.74, the user's point 67): a blow that goes high is for the head */
    int bone;               /* the part of him it is for, by the number of its bone less one (9 — the head); -1 — none can be reached */
    float mid[3];           /* the middle of the part that strikes, in its own axes */
    float goes[3], hang[3]; /* where that middle is when the limb goes by before him (Clip.moment) and the joint the limb hangs on then: from where he stands, he looks along Z */
    float raise;            /* how much the limb has to be lifted for it by then, radians */
    float nearest;          /* how near its middle has come to that part */
    int gone;               /* it has gone by */
    BYTE *brushed;          /* the part of the limb that has met something else of him on its way there (his hands, held before his face, do not save him) */
    int brushed_bone;
    float place0[3], turn0[BONES][4];
    float pose[BONES][4][3], place[3];
    int posed, told, touched, met, around, swished;
    BYTE *who_touched[MAX_TOLD], *who_met[MAX_MET], *who_around[MAX_MET];
    float where_touched[MAX_TOLD][3], power_touched[MAX_TOLD];
} Film;

static const Strike NoStrike = {0};
/* the blow that is on its way */
static const Strike *Now(const Film *f) { return f->clip->strikes ? &f->clip->strike[f->now] : &NoStrike; }

static Clip g_clips[MAX_CLIPS];
static int g_clip_count, g_on;
/* who holds his hands before him, how far they are up by now, where in the clip he is, seconds */
static struct { BYTE *who; Clip *clip; DWORD until, last; float shut, at; } g_guards[MAX_GUARDS];
static int g_guarded;
static Film g_films[MAX_FILMS];
static volatile LONG g_playing;
static LONG g_order;
static DWORD g_ends[256];     /* how an order ended: the order * 4 + FILM_… */

/* ------------------------------------------------------------------ the clips (eck_motions.bin) */

static int Load(const wchar_t *dir)
{
    wchar_t path[MAX_PATH];
    DWORD head[2];
    FILE *f;
    int i;
    _snwprintf_s(path, MAX_PATH, _TRUNCATE, L"%s\\eck_motions.bin", dir);
    if (_wfopen_s(&f, path, L"rb") || !f)
        return 0;
    if (fread(head, 4, 2, f) != 2 || head[0] != FILE_MAGIC || head[1] > MAX_CLIPS)
    {
        Log("motions off file=not-ours-or-newer");
        fclose(f);
        return 0;
    }
    for (i = 0; i < (int)head[1]; i++)
    {
        Clip *c = &g_clips[g_clip_count];
        struct { DWORD id; int frames, bones, flags, strikes; float fps, leg, turn; } h;
        float *data;
        size_t n;
        int k;
        if (fread(&h, sizeof h, 1, f) != 1 || h.bones != BONES || h.frames < 2 || h.frames > 20000 || h.strikes < 0 || h.strikes > MAX_STRIKES || !(h.fps > 0) || !(h.leg > 1) ||
            fread(c->strike, sizeof(Strike), h.strikes, f) != (size_t)h.strikes)
            break;
        for (k = 0; k < h.strikes && c->strike[k].bone >= 1 && c->strike[k].bone <= BONES && c->strike[k].from >= 0 && c->strike[k].to >= c->strike[k].from && c->strike[k].to < h.frames; k++)
            ;
        if (k < h.strikes)
            break;
        n = (size_t)h.frames * FRAME;
        data = (float *)malloc(n * 4);
        if (!data || fread(data, 4, n, f) != n)
        {
            free(data);
            break;
        }
        c->id = h.id;
        c->frames = h.frames;
        c->flags = h.flags;
        c->strikes = h.strikes;
        c->fps = h.fps;
        c->leg = h.leg;
        c->turn = h.turn;
        c->data = data;
        g_clip_count++;
    }
    fclose(f);
    if (i < (int)head[1])
        Log("motions file is cut at clip %d", i);
    return g_clip_count;
}

/* mirrored — left for right, when the file has it so too */
static Clip *ClipOf(DWORD id, int mirrored)
{
    Clip *plain = NULL;
    int i;
    for (i = 0; i < g_clip_count; i++)
        if (g_clips[i].id == id)
        {
            if (((g_clips[i].flags & CLIP_MIRRORED) != 0) == (mirrored != 0))
                return &g_clips[i];
            plain = &g_clips[i];
        }
    return plain;
}

/* ------------------------------------------------------------------ a clip that plays (all in the world's thread) */

static Film *FilmOf(BYTE *who)
{
    int i;
    for (i = 0; i < MAX_FILMS; i++)
        if (g_films[i].order && g_films[i].who == who)
            return &g_films[i];
    return NULL;
}

/* how high the floor under a place is (the game's own query: what is built, what stands there, no people); 0 — there is none near */
static int Below(BYTE *who, const float place[3], float *height)
{
    static const float down[3] = {0, -1, 0};
    const float *shift = (const float *)(PTRAT(PTRAT(who, 0x18), 0x130) + 0x64);
    float from[3], out[3];
    int i;
    for (i = 0; i < 3; i++)
        from[i] = place[i] + shift[i];
    if (!((char (*)(const float *, const float *, float, float, float *))GAME(0x150880))(from, down, 400, 5, out))
        return 0;
    *height = out[1] - shift[1];
    return 1;
}

static int Stands(BYTE *who)
{
    DWORD state = U32AT(who, 0xDF4);
    return (state & 0xA00) == 0;
}

/* the part of a body by the number of its bone less one */
static BYTE *PartOf(BYTE *who, int bone)
{
    int n = (int)U32AT(who, 0x910), i;
    for (i = 0; i < n && i < 64; i++)
        if ((int)U32AT(PTRAT(PTRAT(who, 0x918), i * 8), 0x468) == bone)
            return PTRAT(PTRAT(who, 0x918), i * 8);
    return NULL;
}

/* from here on, in the clip, a blow is a high one: for a man the lower end of his breastbone; a low one is for the legs */
#define HIGH(clip) (1.35f * (clip)->leg)
#define LOW(clip) (0.7f * (clip)->leg)

/* the blow is of a leg, not of an arm */
static int Leg(const Strike *s) { return s->bone >= 2 && s->bone <= 7; }

/* how thick the parts are, by the numbers of their bones: the hips, the legs, the belly, the chest, the head, the arms */
static const float Thick[BONES] = {15, 9, 6, 5, 9, 6, 5, 14, 17, 11, 9, 6, 5, 9, 6, 5, 5, 5};

/* the hips, the belly, the chest: what the limbs hang on */
static int Trunk(int bone) { return bone == 0 || bone == 7 || bone == 8; }

/* where the middle of the limb that strikes goes by before him, by the lengths of his own bones */
static void AtMoment(Film *f)
{
    const Clip *c = f->clip;
    const Strike *s = Now(f);
    int at = min((int)(s->moment + 0.5f), c->frames - 1), path[BONES], n = 0, b, k, i;
    const float *one = c->data + (size_t)at * FRAME;
    float rows[9], place[3], v[3];
    memset(f->mid, 0, 12);
    for (k = 0; k < 4; k++)
        for (i = 0; i < 3; i++)
            f->mid[i] += F32AT(f->part[s->bone - 1], 0x58 + k * 12 + i * 4) / 4;
    for (b = s->bone - 1; b >= 0 && n < BONES; b = f->parent[b])
        path[n++] = b;
    for (i = 0; i < 3; i++)
        place[i] = one[i] * f->scale;
    Rows(one + 3, rows);
    for (k = n - 2; k >= 0; k--)
    {
        b = path[k];
        Turned((float *)(f->part[b] + 0x300), rows, v);
        for (i = 0; i < 3; i++)
            place[i] += v[i];
        if (Trunk(f->parent[b]))
            memcpy(f->hang, place, 12);
        Rows(one + 3 + b * 4, rows);
    }
    Turned(f->mid, rows, v);
    for (i = 0; i < 3; i++)
        f->goes[i] = place[i] + v[i];
}

/* where a part of him will be when the limb goes by: he moves on as he does now, but nobody does so for long */
static void WillBe(const Film *f, BYTE *part, float out[3])
{
    float left = (Now(f)->moment - f->time * f->clip->fps) / f->clip->fps / f->speed, x = (F32AT(f->foe, 0x120) - F32AT(f->foe, 0x150)) * STEPS,
          z = (F32AT(f->foe, 0x128) - F32AT(f->foe, 0x158)) * STEPS, n = sqrtf(x * x + z * z), k = n > 220 ? 220 / n : 1;
    left = (left < 0 ? 0 : min(left, 0.35f)) * 0.8f * k;
    out[0] = F32AT(part, 0x280) + x * left;
    out[1] = F32AT(part, 0x284);
    out[2] = F32AT(part, 0x288) + z * left;
}

/* 1 — the limb can be led to a place: how far aside he has to turn for it, how much nearer to step, how much the limb is to be lifted at the joint it hangs on */
static int Reaches(const Film *f, const float to[3], float *turn, float *step, float *raise)
{
    float x = f->goes[0] - f->hang[0], y = f->goes[1] - f->hang[1], z = f->goes[2] - f->hang[2], flat = sqrtf(x * x + z * z), r = sqrtf(flat * flat + y * y), up, a, mx, mz, dx, dz, d;
    if (flat < 5 || r < 10)
        return 0;
    up = (to[1] - f->origin[1] - f->hang[1]) / r;
    if (fabsf(up) > 0.94f)
        return 0;
    a = asinf(up);
    *raise = a - atan2f(y, flat);
    if (fabsf(*raise) > 0.8f)
        return 0;
    /* lifted, it comes less far */
    mx = f->hang[0] + x / flat * r * cosf(a);
    mz = f->hang[2] + z / flat * r * cosf(a);
    dx = to[0] - f->origin[0];
    dz = to[2] - f->origin[2];
    d = max(sqrtf(dx * dx + dz * dz), fabsf(mx) + 1);
    *step = sqrtf(d * d - mx * mx) - mz;
    *turn = Wrap(atan2f(dx, dz) - atan2f(mx, mz + *step) - f->yaw);
    return 1;
}

/* a blow of the leg, or of the arm, that would go over his head or under his arms is lifted or lowered at the joint it hangs on, round the moment it comes (Meant says how much) */
static void Aim(Film *f, float at, float rows[BONES][9], float places[BONES][3])
{
    const Strike *now = Now(f);
    int s = now->bone - 1, b, k, chain[4], n = 0;
    /* (a tenth of a second and more on both sides of the moment, whatever number of frames that is) */
    float t = (at - now->moment) / f->clip->fps * 60, w = Smooth((t + 20) / 10) * Smooth((15 - t) / 10), r, x, z, turn = 0, q[4], m[9], *hip;
    if (s < 0 || !f->foe)
        return;
    /* the shoulder or the hip: up from the hand or the foot while the parts are of a limb */
    for (b = s; b >= 0 && n < 4; b = f->parent[b])
    {
        int up = f->parent[b];
        chain[n++] = b;
        if (up < 0 || Trunk(up))
            break;
    }
    hip = places[chain[n - 1]];
    x = places[s][0] - hip[0];
    z = places[s][2] - hip[2];
    r = sqrtf(x * x + z * z);
    if (w > 0 && r > 20)
        turn = f->raise * w;
    /* not at a jerk: he may bend while it goes */
    f->lift += (turn - f->lift) * 0.3f;
    if (fabsf(f->lift) < 0.002f || r < 1)
        return;
    /* round the level line across the way to the foot: up is away from it */
    q[0] = -z / r * sinf(f->lift / 2);
    q[1] = 0;
    q[2] = x / r * sinf(f->lift / 2);
    q[3] = cosf(f->lift / 2);
    Rows(q, m);
    for (k = n - 1; k >= 0; k--)
    {
        float *p = places[chain[k]], v[3], turned[9];
        int i;
        for (i = 0; i < 3; i++)
            v[i] = p[i] - hip[i];
        Turned(v, m, v);
        if (k < n - 1)
            for (i = 0; i < 3; i++)
                p[i] = hip[i] + v[i];
        for (i = 0; i < 3; i++)
            Turned(rows[chain[k]] + i * 3, m, turned + i * 3);
        memcpy(rows[chain[k]], turned, 36);
    }
}

/* 1 — the part is of a limb: of the hand or the foot (its bone from 1), up to the hip or the shoulder */
static int OfLimb(const Film *f, int bone, int b)
{
    int s = bone - 1, n;
    for (n = 0; s >= 0 && n < 4 && s != 0 && s != 7 && s != 8; n++, s = f->parent[s])
        if (s == b)
            return 1;
    return 0;
}

/* the limb's own weight, or next to none: then it moves nobody (the contacts share a push by one through the mass) */
static void Weigh(Film *f, int own)
{
    int b;
    for (b = 0; b < BONES; b++)
        if (OfLimb(f, Now(f)->bone, b))
            F32AT(f->part[b], 0x54) = f->weight[b] * (own ? 1 : 400);
    f->real_limb = own;
}

#define NEARLY 65.0f        /* centimetres: four or five steps of the world before it is there */
#define WARNS 0.36f         /* seconds: so long before a leg lands on him he sees it */

/* 1 — the blow that is on its way goes over him: he has ducked under a leg that flies high */
static int Ducks(BYTE *him, const Film *f)
{
    const Strike *s = Now(f);
    return Leg(s) && s->high >= LOW(f->clip) && MotionEvades(him);
}

/* 1 — an arm, from the shoulder to the hand */
static int Arm(int bone) { return bone >= 10 && bone < BONES; }

/* how a part is held after the blow has met somebody: how much of what is lacking a step puts right, and how far it carries at most, centimetres. The limb is let go for a moment and taken
   back slowly, the rest of him gives way a little; 0 — nothing holds it, 1 — it is where the clip has it */
static float Grip(const Film *f, int b, float *most)
{
    float t = f->hit;
    if (t < 0 || t > 0.9f)
        return 1;
    *most = 7.5f + (t > 0.5f ? (t - 0.5f) * 30 : 0);
    if (OfLimb(f, f->limb, b))
        return t < 0.03f ? 0 : 0.06f + 0.3f * Smooth((t - 0.03f) / 0.35f) + 0.6f * Smooth((t - 0.5f) / 0.4f);
    return 0.3f + 0.7f * Smooth(t / 0.35f);
}

/* he sways: everything turned a little round a level line through the foot he stands on */
static void Sway(Film *f, float rows[BONES][9], float places[BONES][3])
{
    float t = f->hit / 0.2f, a = 0.12f * t * expf(1 - t), q[4], m[9];
    int b, i;
    if (f->hit < 0 || a < 0.003f)
        return;
    for (i = 0; i < 3; i++)
        q[i] = f->sway[i] * sinf(a / 2);
    q[3] = cosf(a / 2);
    Rows(q, m);
    for (b = 0; b < BONES; b++)
    {
        float v[3], turned[9];
        for (i = 0; i < 3; i++)
            v[i] = places[b][i] - f->foot[i];
        Turned(v, m, v);
        for (i = 0; i < 3; i++)
            places[b][i] = f->foot[i] + v[i];
        for (i = 0; i < 3; i++)
            Turned(rows[b] + i * 3, m, turned + i * 3);
        memcpy(rows[b], turned, 36);
    }
}

static void End(Film *f, int how, int free_);
static void Unsteady(BYTE *who);
int MotionEvades(BYTE *who);

/* what he weighs, also in the middle of a movement of ours, when his parts are light */
static float Heavy(BYTE *who)
{
    int n = (int)U32AT(who, 0x910), i;
    float m = 0;
    Film *f = g_playing ? FilmOf(who) : NULL;
    if (f)
    {
        for (i = 0; i < BONES; i++)
            m += f->weight[i] > 1e-6f ? 1 / f->weight[i] : 0;
        return m;
    }
    for (i = 0; i < n && i < 64; i++)
    {
        float one = F32AT(PTRAT(PTRAT(who, 0x918), i * 8), 0x54);
        if (one > 1e-6f)
            m += 1 / one;
    }
    return m;
}

/* who has been struck off his feet (0.9.74, the user's point 67). The game lets one fall whose balance (+0x12B0) is gone — it is kept at nought till the game has him falling (the state 0x200) — and
   raises him by itself when he has lain a while. Its muscles (+0x590) would set him down carefully: they are off at first and come back while he lies. */
#define FELLED 24
#define LIMP 320                /* milliseconds */
#define LIMP_ENDS 1100
#define DOWN 700                /* so long he does not begin to rise: with a foot still on the floor (+0x12FC) the game would raise him before he has fallen (FUN_100162c10) */
static struct { BYTE *who; DWORD from; float was; } g_felled[FELLED];

int MotionFelled(BYTE *who)
{
    int i;
    for (i = 0; i < FELLED; i++)
        if (g_felled[i].who == who)
            return 1;
    return 0;
}

/* before his own step */
static void Falls(BYTE *who)
{
    int i;
    for (i = 0; i < FELLED; i++)
        if (g_felled[i].who == who)
        {
            DWORD t = SIM_NOW() - g_felled[i].from, state = U32AT(who, 0xDF4);
            /* dead or senseless: the game has him */
            if ((state & 0x800) || (U32AT(who, 0xDF8) & 0x30))
            {
                g_felled[i].who = NULL;
                return;
            }
            if (t < 450)
                F32AT(who, 0x12B0) = 0;
            if (t < DOWN)
            {
                who[0x12FC] = 0;
                U32AT(who, 0x119C) = 0;
                if (state == 0x300)
                    U32AT(who, 0xDF4) = 0x200;
            }
            F32AT(who, 0x590) = t >= LIMP_ENDS ? g_felled[i].was : g_felled[i].was * Smooth(((float)t - LIMP) / (LIMP_ENDS - LIMP));
            if (t >= LIMP_ENDS)
                g_felled[i].who = NULL;
            return;
        }
}

/* a leg has landed on his head: he goes down the way it flies, the head first, his feet last — a little off the floor, so that he falls and does not trip. v — the way, how fast it flew;
   k — how light he is for the one who strikes */
static void Fell(BYTE *him, const float *v, float speed, float k)
{
    BYTE *head = PartOf(him, 9);
    float flat = sqrtf(v[0] * v[0] + v[2] * v[2]), floor_, high, top;
    int n = (int)U32AT(him, 0x910), i, j, slot = -1;
    if (!head || flat < 1)
        return;
    for (i = 0; i < FELLED; i++)
        if (g_felled[i].who == him || (slot < 0 && !g_felled[i].who))
            slot = i;
    if (slot < 0)
        return;
    k = k < 0.7f ? 0.7f : min(k, 1.2f);
    top = (400 + 0.11f * (min(speed, 1500) - 500)) * k;
    if (!Below(him, (float *)(him + 0x2C4), &floor_))
        floor_ = F32AT(him, 0xAE0);
    high = max(60, F32AT(head, 0x284) - floor_);
    for (i = 0; i < n && i < 64; i++)
    {
        BYTE *part = PTRAT(PTRAT(him, 0x918), i * 8);
        float h = (F32AT(part, 0x284) - floor_) / high, fast, up;
        h = h < 0 ? 0 : min(h, 1.1f);
        fast = top * (0.10f + 0.90f * h * h) * (part == head ? 1.2f : 1) / STEPS;
        up = (60 + 90 * h) * k / STEPS;
        for (j = 0; j < 4; j++)
        {
            /* (of what he had, and of what the leg has pushed him already, only a part: he goes down here and does not fly) */
            float *now = (float *)(part + 0x120 + j * 12), *was = (float *)(part + 0x150 + j * 12), x = now[0] - was[0], y = now[1] - was[1], z = now[2] - was[2], had = sqrtf(x * x + y * y + z * z),
                  keep = 0.35f * (had > 250 / STEPS ? 250 / STEPS / had : 1);
            was[0] = now[0] - x * keep - v[0] / flat * fast;
            was[1] = now[1] - y * keep - up;
            was[2] = now[2] - z * keep - v[2] / flat * fast;
        }
    }
    Unsteady(him);
    if (g_felled[slot].who != him)
        g_felled[slot].was = max(0.5f, F32AT(him, 0x590));
    g_felled[slot].from = SIM_NOW();
    g_felled[slot].who = him;
    F32AT(him, 0x12B0) = 0;
    F32AT(him, 0x590) = 0;
    /* (a step he was pushed to is no longer his) */
    him[0x12EE] = 0;
    StruckDown(him, (float *)(head + 0x280));
    Log("motion fells who %u at %.1f m/s of the head", (DWORD)(ULONG_PTR)him, top / 100);
}

/* his legs are taken from under him (0.9.77): the feet go the way the leg flies, the trunk hangs over nothing and comes down with a turn the other way — he lands on his side or his back where he
   stood. v — the way, how fast it flew; k — how light he is for the one who sweeps */
static void Swept(BYTE *him, const float *v, float speed, float k)
{
    float flat = sqrtf(v[0] * v[0] + v[2] * v[2]), floor_, high, top;
    BYTE *head = PartOf(him, 9);
    int n = (int)U32AT(him, 0x910), i, j, slot = -1;
    if (!head || flat < 1)
        return;
    for (i = 0; i < FELLED; i++)
        if (g_felled[i].who == him || (slot < 0 && !g_felled[i].who))
            slot = i;
    if (slot < 0)
        return;
    k = k < 0.7f ? 0.7f : min(k, 1.2f);
    top = (330 + 0.08f * (min(speed, 1500) - 500)) * k;
    if (!Below(him, (float *)(him + 0x2C4), &floor_))
        floor_ = F32AT(him, 0xAE0);
    high = max(60, F32AT(head, 0x284) - floor_);
    for (i = 0; i < n && i < 64; i++)
    {
        BYTE *part = PTRAT(PTRAT(him, 0x918), i * 8);
        float h = (F32AT(part, 0x284) - floor_) / high, fast, up;
        h = h < 0 ? 0 : min(h, 1.1f);
        /* (the feet the fastest, the hips hardly, the head a little back) */
        fast = top * (1.05f - 1.75f * h + 0.35f * h * h) / STEPS;
        up = (170 * (1 - h) + 15) * k / STEPS;
        for (j = 0; j < 4; j++)
        {
            float *now = (float *)(part + 0x120 + j * 12), *was = (float *)(part + 0x150 + j * 12);
            was[0] = now[0] - (now[0] - was[0]) * 0.3f - v[0] / flat * fast;
            was[1] = now[1] - up;
            was[2] = now[2] - (now[2] - was[2]) * 0.3f - v[2] / flat * fast;
        }
    }
    Unsteady(him);
    if (g_felled[slot].who != him)
        g_felled[slot].was = max(0.5f, F32AT(him, 0x590));
    g_felled[slot].from = SIM_NOW();
    g_felled[slot].who = him;
    F32AT(him, 0x12B0) = 0;
    F32AT(him, 0x590) = 0;
    him[0x12EE] = 0;
    StruckDown(him, (float *)(him + 0x280));
    Log("motion sweeps who %u at %.1f m/s", (DWORD)(ULONG_PTR)him, top / 100);
}

/* what the leg brings, goes into him: the part that is hit takes the most of it. The speed of a body is how far its points have come in a step (+0x120 less +0x150). It is the same whether he is
   counted here or in the game of another player: n — the speed of the limb, what the one who strikes weighs (a fist brings half of what a leg does), the bone it has met (from 1; 0 — a shield),
   what becomes of him (THROWN_…) */
void MotionThrown(BYTE *him, BYTE *by, const float *n6)
{
    float v[6], speed, his, mine, all, hit[3];
    int n = (int)U32AT(him, 0x910), bone, i, j, k, how, shut;
    memcpy(v, n6, sizeof v);
    speed = sqrtf(v[0] * v[0] + v[1] * v[1] + v[2] * v[2]);
    mine = v[3];
    bone = (int)v[4] - 1;
    how = (int)v[5];
    /* behind his hands he reels from what would have thrown him down; a leg that sweeps goes under them */
    shut = how != THROWN_SWEPT && MoveShields(him, by) < 1;
    if (shut)
    {
        how = how == THROWN_DOWN ? THROWN_REELS : how == THROWN_REELS ? THROWN_ON : how;
        for (i = 0; i < 3; i++)
            v[i] *= 0.6f;
        speed *= 0.6f;
    }
    /* (in a movement of his own he is light) */
    if (g_playing && how != THROWN_ON && speed >= 100 && FilmOf(him))
        End(FilmOf(him), FILM_BROKEN, 1);
    his = Heavy(him);
    if (!(speed >= 100 && speed < 5000) || his < 1 || !(mine >= 1))
        return;
    if (how == THROWN_SWEPT && (U32AT(him, 0xDF4) & 0xA00) == 0)
    {
        if (his < mine * 2.2f)
        {
            Swept(him, v, speed, sqrtf(mine / his));
            return;
        }
        how = THROWN_REELS;
    }
    if (how == THROWN_REELS && (U32AT(him, 0xDF4) & 0xA00) == 0 && his < mine * 4)
    {
        /* one who has little strength left goes down from a fist too */
        float left = F32AT(him, 0x103C) > 0.01f ? F32AT(him, 0xD58) / F32AT(him, 0x103C) : 1;
        if (left < 0.4f && his < mine * 2 && !shut)
            how = THROWN_DOWN;
        else
        {
            F32AT(him, 0x12B0) = min(F32AT(him, 0x12B0), 0.45f);
            StruckDown(him, (float *)(him + 0x280));
            Log("motion staggers who %u, %.0f%% of his strength left%s", (DWORD)(ULONG_PTR)him, left * 100, shut ? ", behind his hands" : "");
        }
    }
    /* (somebody of twice and a half his weight kicks him down wherever he meets him) */
    if ((U32AT(him, 0xDF4) & 0xA00) == 0 && (how == THROWN_DOWN || (speed >= 400 && mine > his * 2.5f && bone >= 0)))
    {
        if (his < mine * 2 || mine > his * 2.5f)
        {
            Fell(him, v, speed, sqrtf(mine / his));
            return;
        }
        if (his >= mine * 2)
        {
            /* a troll, an ogre: too heavy to go down, but he reels (below 0.6 the game has him lose his step, below 0.3 he would fall) */
            F32AT(him, 0x12B0) = min(F32AT(him, 0x12B0), 0.4f);
            StruckDown(him, (float *)(him + 0x280));
            Log("motion staggers who %u, he weighs %.1f of the other", (DWORD)(ULONG_PTR)him, his / mine);
        }
    }
    /* a fifth of his own weight at the speed of the foot; no faster than two and a half metres a second for the whole of him */
    all = min(speed * 0.2f * mine / his, 250) / speed;
    memcpy(hit, him + 0xB34, 12);
    for (i = 0; i < n && i < 64; i++)
        if ((int)U32AT(PTRAT(PTRAT(him, 0x918), i * 8), 0x468) == (bone >= 0 ? bone : 8))
            memcpy(hit, PTRAT(PTRAT(him, 0x918), i * 8) + 0x280, 12);
    /* out of a movement of his own such a blow throws him */
    if (g_playing && FilmOf(him) && all * speed > 80)
        End(FilmOf(him), FILM_BROKEN, 1);
    for (i = 0; i < n && i < 64; i++)
    {
        BYTE *part = PTRAT(PTRAT(him, 0x918), i * 8);
        float x = F32AT(part, 0x280) - hit[0], y = F32AT(part, 0x284) - hit[1], z = F32AT(part, 0x288) - hit[2];
        float share = 0.6f + 1.2f * expf(-sqrtf(x * x + y * y + z * z) / (30 * F32AT(him, 0x410)));
        for (j = 0; j < 4; j++)
            for (k = 0; k < 3; k++)
                F32AT(part, 0x150 + j * 12 + k * 4) -= v[k] * (k == 1 ? 0.35f : 1) * all * share / STEPS;
    }
}

/* the limb has met somebody: how fast it flew says how he is thrown, and he himself a little */
static void Meets(Film *f, BYTE *him, const BYTE *with, int bone, int stopped)
{
    const Strike *s = Now(f);
    float v[3], flat, n;
    int i, b, low = 0, leg = Leg(s);
    if (f->landed)
        return;
    f->landed = 1;
    f->limb = s->bone;
    f->hit = 0;
    for (i = 0; i < 3; i++)
        v[i] = (F32AT(with, 0x120 + i * 4) - F32AT(with, 0x150 + i * 4)) * STEPS;
    flat = sqrtf(v[0] * v[0] + v[2] * v[2]);
    n = sqrtf(flat * flat + v[1] * v[1]);
    if (flat > 1)
    {
        /* a leg weighs a sixth of him, and half of it flies at half of the speed of the foot; not all of that comes back */
        float back = min(n, 1500) * (leg ? 0.07f : 0.03f);
        f->back[0] = -v[0] / flat * back;
        f->back[2] = -v[2] / flat * back;
        /* the level line across that way: he leans the way he is thrown */
        f->sway[0] = f->back[2] / back;
        f->sway[2] = -f->back[0] / back;
    }
    /* the foot he stands on: the lower of the two */
    for (b = 3; b <= 6; b += 3)
        if (!OfLimb(f, s->bone, b) && (!low || F32AT(f->part[b], 0x2C8) < F32AT(f->part[low], 0x2C8)))
            low = b;
    memcpy(f->foot, f->part[low] + 0x2C4, 12);
    /* everything has its weight again: what the limb was stopped by, the whole of him feels through the joints */
    for (b = 0; b < BONES; b++)
        F32AT(f->part[b], 0x54) = f->weight[b];
    f->real_limb = 1;
    /* (on a shield the most of it is lost; a body another game counts is thrown there) */
    {
        float told[6];
        int how = THROWN_ON;
        memcpy(told, v, 12);
        told[3] = Heavy(f->who) * (stopped ? 0.4f : 1) * (leg ? 1 : 0.5f);
        told[4] = (float)bone;
        /* a leg on the head: down he goes, the way the leg flies and a little away from the one who strikes. Of who is so tall that no leg comes to his head, the highest part it reaches */
        if (!stopped && s->fells == FELLS_USUAL && leg && n >= 400 && (bone == 10 || (f->bone > 0 && f->bone != 9 && bone == f->bone + 1 && s->high > HIGH(f->clip))))
            how = THROWN_DOWN;
        if (!stopped && s->fells == FELLS_ALWAYS && n >= 250)
            how = THROWN_DOWN;
        if (!stopped && s->fells == FELLS_REELS)
            how = THROWN_REELS;
        if (s->fells == FELLS_SWEEPS && bone != 0)
            how = THROWN_SWEPT;
        told[5] = (float)how;
        if (how == THROWN_DOWN && flat > 1)
        {
            float x = F32AT(him, 0x2C4) - F32AT(f->who, 0x2C4), z = F32AT(him, 0x2CC) - F32AT(f->who, 0x2CC), d = max(1, sqrtf(x * x + z * z));
            x = v[0] / flat * 0.85f + x / d * 0.5f;
            z = v[2] / flat * 0.85f + z / d * 0.5f;
            d = max(0.1f, sqrtf(x * x + z * z));
            told[0] = x / d * flat;
            told[2] = z / d * flat;
        }
        if (!NetStep(him, STEP_THROWN, told, NULL))
            MotionThrown(him, f->who, told);
        /* the leg has given him what it had */
        if (how == THROWN_DOWN || how == THROWN_SWEPT)
            for (b = 0; b < BONES; b++)
                if (OfLimb(f, s->bone, b))
                    for (i = 0; i < 12; i++)
                        F32AT(f->part[b], 0x150 + i * 4) = F32AT(f->part[b], 0x120 + i * 4) - 0.35f * (F32AT(f->part[b], 0x120 + i * 4) - F32AT(f->part[b], 0x150 + i * 4));
    }
    Log("motion %X met at %.1f m/s", f->clip->id, n / 100);
}

/* where every part is to be now: the clip's frame, turned to where he looks, on the floor he stands on; at first it grows out of the pose he was in */
static void Pose(Film *f)
{
    const Clip *c = f->clip;
    float at = f->time * c->fps, u, w = f->in > 0 ? Smooth(f->real / f->in) : 1, heading[4], spin[4], rows[BONES][9], places[BONES][3], root[3], m[9], yaw;
    int i = (int)at, k, b, n;
    const float *one, *two;
    if (i >= c->frames - 1)
        i = c->frames - 2;
    u = at - i;
    if (u > 1)
        u = 1;
    one = c->data + (size_t)i * FRAME;
    two = one + FRAME;
    yaw = f->yaw + f->aside;
    heading[0] = heading[2] = 0;
    heading[1] = sinf(yaw / 2);
    heading[3] = cosf(yaw / 2);
    if (f->roll != 0 && w < 1)
    {
        /* he lies on another side than the clip begins on: he is rolled over round the line of his back meanwhile */
        float roll[4];
        roll[0] = roll[1] = 0;
        roll[2] = sinf(f->roll * (1 - w) / 2);
        roll[3] = cosf(f->roll * (1 - w) / 2);
        Mul(heading, roll, spin);
    }
    else
        memcpy(spin, heading, 16);
    /* the pelvis: the way the clip goes, and what is left of his run */
    for (k = 0; k < 3; k++)
        root[k] = (one[k] + (two[k] - one[k]) * u) * f->scale;
    root[0] += f->beside;
    root[2] += f->nearer;
    Rows(heading, m);
    Turned(root, m, root);
    for (k = 0; k < 3; k++)
    {
        /* a run or a fall goes out in a tenth of a second */
        float s = f->slide[k] * 0.1f * (1 - expf(-f->real / 0.1f)), to = f->origin[k] + root[k] + (k == 1 ? 0 : s), from = f->place0[k] + s;
        f->place[k] = from + (to - from) * w;
    }
    n = (int)U32AT(f->who, 0x910);
    for (i = 0; i < n; i++)
    {
        BYTE *part = PTRAT(PTRAT(f->who, 0x918), i * 8);
        float q[4];
        b = (int)U32AT(part, 0x468);
        if (b < 0 || b >= BONES)
            continue;
        Between(one + 3 + b * 4, two + 3 + b * 4, u, q);
        Mul(spin, q, q);
        if (w < 1)
            Between(f->turn0[b], q, w, q);
        Rows(q, rows[b]);
        if (f->parent[b] < 0)
            memcpy(places[b], f->place, 12);
        else
        {
            Turned((float *)(part + 0x300), rows[f->parent[b]], places[b]);
            for (k = 0; k < 3; k++)
                places[b][k] += places[f->parent[b]][k];
        }
    }
    Aim(f, at, rows, places);
    Sway(f, rows, places);
    for (b = 0; b < BONES; b++)
    {
        BYTE *part = f->part[b];
        for (k = 0; k < 4; k++)
        {
            Turned((float *)(part + 0x58 + k * 12), rows[b], f->pose[b][k]);
            f->pose[b][k][0] += places[b][0];
            f->pose[b][k][1] += places[b][1];
            f->pose[b][k][2] += places[b][2];
        }
    }
    f->posed = 1;
}

/* the game's own thought of where he is and where he looks goes after his body */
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

/* who has just leapt up from the floor stands: till the muscles have him he does not fall by himself (he comes out of the clip half bent). A blow ends that */
#define STEADIES 8
static struct { BYTE *who; DWORD from; } g_steady[STEADIES];

static void Steady(BYTE *who)
{
    static int next;
    g_steady[next].who = who;
    g_steady[next].from = SIM_NOW();
    next = (next + 1) % STEADIES;
}

static void Unsteady(BYTE *who)
{
    int i;
    for (i = 0; i < STEADIES; i++)
        if (g_steady[i].who == who)
            g_steady[i].who = NULL;
}

/* 1 — the step of his is made here */
static int Steadied(BYTE *who)
{
    int i;
    for (i = 0; i < STEADIES; i++)
        if (g_steady[i].who == who)
        {
            DWORD state = U32AT(who, 0xDF4);
            float x = F32AT(who, 0xA30) - F32AT(who, 0xBE8), z = F32AT(who, 0xA38) - F32AT(who, 0xBF0), most = 55 * F32AT(who, 0x410);
            if (SIM_NOW() - g_steady[i].from > 700 || (who[0x12EE] && x * x + z * z > most * most) || (state & 0xA00))
            {
                g_steady[i].who = NULL;
                return 0;
            }
            F32AT(who, 0x12B0) = 1;
            ((StepFn)GAME(0x169200))(who);
            if ((U32AT(who, 0xDF4) & 0xF00) == 0x200 || (U32AT(who, 0xDF4) & 0xF00) == 0x100)
            {
                /* the game has found him sinking: he is not */
                U32AT(who, 0xDF4) = state;
                F32AT(who, 0x12B0) = 1;
                ((void (*)(BYTE *))GAME(0x179DE0))(who);
            }
            return 1;
        }
    return 0;
}

/* how — FILM_DONE or FILM_BROKEN. free — nobody has taken him over meanwhile (the game has when he is struck down): he goes on from the pose he is in */
static void End(Film *f, int how, int free_)
{
    BYTE *who = f->who;
    LONG order = f->order;
    int b;
    for (b = 0; b < BONES; b++)
        F32AT(f->part[b], 0x54) = f->weight[b];
    f->order = 0;
    InterlockedDecrement(&g_playing);
    g_ends[order & 255] = (DWORD)order << 2 | how;
    if (free_)
    {
        /* one held in the middle of it may lie or hang: the game sees for itself whether he falls */
        float turned = how == FILM_DONE ? f->clip->turn : 0;
        Face(who, Wrap(f->yaw + f->aside + turned));
        F32AT(who, 0x12B0) = how == FILM_DONE ? 1.0f : 0;
        who[0x12EE] = 0;
        ((void (*)(BYTE *, float *, float))GAME(0x162740))(who, (float *)(who + 0x2C4), 0);
        memcpy(who + 0xA30, who + 0xAB4, 12);
        ((void (*)(BYTE *))GAME(0x179DE0))(who);
        ((void (*)(BYTE *))GAME(0x1794F0))(who);
        if (how == FILM_DONE && (f->clip->flags & CLIP_DOWN))
        {
            /* he lies there: the game raises him as one who has fallen */
            F32AT(who, 0x12B0) = 0;
            U32AT(who, 0xDF4) = 0x200;
        }
        else if (how == FILM_DONE && (f->clip->flags & CLIP_LIES))
        {
            /* one who has just come to himself is weak (the mark 0x20, the strength of his muscles +0x58C grows from nought): he would sink down where he has landed (SEEN: at the beginning
               of the story and after a faint he leapt up and fell three times in a row) */
            if ((U32AT(who, 0xDF8) & 0x30) && F32AT(who, 0xDCC) < 1)
            {
                /* …and slow: 0.4 of his tempo, which the game gives back eight seconds later, as long as the mark is there (FUN_100156b20). It goes with the mark, as there. SEEN till 0.9.81: he kept 0.4 for the rest
                   of the level, every blow of his two and a half times too slow */
                F32AT(who, 0xDCC) = 1;
                ((float (*)(BYTE *))GAME(0x1660A0))(who);
            }
            U32AT(who, 0xDF8) &= ~0x30u;
            F32AT(who, 0x58C) = F32AT(who, 0x590) = 1;
            Steady(who);
        }
    }
    Log("motion %X %s at %.2f of %.2f s", f->clip->id, how == FILM_DONE ? "done" : "broken off", f->time, (f->clip->frames - 1) / f->clip->fps);
}

/* the distance between two pieces of straight lines */
static float Apart(const float a0[3], const float a1[3], const float b0[3], const float b1[3])
{
    float u[3], v[3], w[3], a = 0, b = 0, c = 0, d = 0, e = 0, n, s, t, sum = 0;
    int i;
    for (i = 0; i < 3; i++)
    {
        u[i] = a1[i] - a0[i];
        v[i] = b1[i] - b0[i];
        w[i] = a0[i] - b0[i];
        a += u[i] * u[i];
        b += u[i] * v[i];
        c += v[i] * v[i];
        d += u[i] * w[i];
        e += v[i] * w[i];
    }
    n = a * c - b * b;
    s = n > 1e-4f ? (b * e - c * d) / n : 0;
    s = s < 0 ? 0 : s > 1 ? 1 : s;
    t = c > 1e-4f ? (b * s + e) / c : 0;
    if (t < 0 || t > 1)
    {
        t = t < 0 ? 0 : 1.0f;
        s = a > 1e-4f ? (b * t - d) / a : 0;
        s = s < 0 ? 0 : s > 1 ? 1 : s;
    }
    for (i = 0; i < 3; i++)
    {
        float x = w[i] + u[i] * s - v[i] * t;
        sum += x * x;
    }
    return sqrtf(sum);
}

/* from the joint of a part through its middle to its other end */
static void Ends(BYTE *part, float from[3], float to[3])
{
    int i;
    for (i = 0; i < 3; i++)
    {
        from[i] = F32AT(part, 0x2C4 + i * 4);
        to[i] = 2 * F32AT(part, 0x280 + i * 4) - from[i];
    }
}

static void Brushes(Film *f, BYTE *with, int bone)
{
    if (f->brushed)
        return;
    f->brushed = with;
    f->brushed_bone = bone;
}

static void Touched(Film *f, BYTE *him, BYTE *with, int bone, float at, int stopped)
{
    int k;
    for (k = 0; k < f->met && f->who_met[k] != him; k++)
        ;
    if (k < f->met || f->met == MAX_MET)
        return;
    f->who_met[f->met++] = him;
    Meets(f, him, with, stopped ? 0 : bone, stopped);
    Log("motion %X %s at frame %.0f bone %d turned %.2f nearer %.0f lifted %.2f, %.0f cm from the middle of bone %d", f->clip->id, stopped ? "is stopped" : "touches", at, bone, f->aside,
        f->nearer, f->lift, f->nearest > 999 ? -1 : f->nearest, f->bone + 1);
    if (stopped || f->touched == MAX_TOLD)
        return;
    f->who_touched[f->touched] = him;
    f->power_touched[f->touched] = Now(f)->power;
    memcpy(f->where_touched[f->touched++], with + 0x2C4, 12);
}

/* whom the limb that strikes touches: the pairs of bodies the game found in one another at the step before, and whom it goes through between two
   steps (it makes ten metres a second) */
static void Touches(Film *f)
{
    const Strike *s = Now(f);
    BYTE *world = PTRAT(f->who, 0x4D0), *solver = world ? PTRAT(world, 0xE8) : NULL, *pairs = solver ? PTRAT(solver, 0x1A0) : NULL, *limb[2];
    int n = solver ? (int)U32AT(solver, 0x194) : 0, i, k, side;
    float at = f->time * f->clip->fps;
    int waits = 0;
    if (!s->bone || at > s->to)
        return;
    /* (the game makes the list when two bodies meet for the first time: before that there is none, and the leg flies all the same) */
    if (!pairs)
        n = 0;
    limb[0] = f->part[s->bone - 1];
    /* the sound of a swing grows for some 0.15 s: it is begun so much before the limb flies its fastest */
    if (!f->swished && at >= s->from - SWISH_GROWS * f->clip->fps)
    {
        f->swished = 1;
        Swish(f->who, (float *)(limb[0] + 0x2C4));
    }
    if (at < s->from)
        return;
    /* the limb is on its way to his head (or what else of him it is for): his arms before it do not count till it has gone by, nor does his shoulder when it is nearly there */
    if (f->foe && f->bone >= 0 && !f->landed && Alive(f->foe))
    {
        BYTE *part = PartOf(f->foe, f->bone);
        float x, y, z, d;
        if (part)
        {
            x = F32AT(limb[0], 0x280) - F32AT(part, 0x280);
            y = F32AT(limb[0], 0x284) - F32AT(part, 0x284);
            z = F32AT(limb[0], 0x288) - F32AT(part, 0x288);
            d = sqrtf(x * x + y * y + z * z);
            f->gone = f->gone || (f->nearest < 50 && d > f->nearest + 2);
            waits = at < s->moment + 0.05f * f->clip->fps && !f->gone;
            f->nearest = min(f->nearest, d);
        }
    }
    /* (with a leg's own weight it goes through his guard: lighter ones his hands have stopped) */
    if (!f->real_limb)
        Weigh(f, 1);
    limb[1] = f->parent[s->bone - 1] >= 0 ? f->part[f->parent[s->bone - 1]] : NULL;
    for (i = 0; i < n && i < 4096; i++)
    {
        BYTE *pair = pairs + (size_t)i * 0xD4;
        for (side = 0; side < 2; side++)
        {
            BYTE *mine = PTRAT(pair, side * 8), *his = PTRAT(pair, 8 - side * 8), *him;
            if (!mine || !his || (mine != limb[0] && mine != limb[1]))
                continue;
            him = PTRAT(his, 0x420);
            /* a shield (+0xBF8) stops it; a blade in the way does not */
            if (him && him != f->who && (U32AT(him, 0xC) & 0xFF000000) == 0x1A000000 && ((int)U32AT(his, 0x468) >= 0 || his == PTRAT(him, 0xBF8)) && !Ducks(him, f))
            {
                if (waits && him == f->foe && (int)U32AT(his, 0x468) >= 0 && (int)U32AT(his, 0x468) != f->bone && (f->nearest < NEARLY || Arm((int)U32AT(his, 0x468))))
                    Brushes(f, mine, (int)U32AT(his, 0x468) + 1);
                else
                    Touched(f, him, mine, (int)U32AT(his, 0x468) + 1, at, (int)U32AT(his, 0x468) < 0);
            }
        }
    }
    for (k = 0; k < f->around; k++)
    {
        BYTE *him = f->who_around[k];
        if (Ducks(him, f))
            continue;
        for (i = 0; i < (int)U32AT(him, 0x910) && i < 64; i++)
        {
            BYTE *his = PTRAT(PTRAT(him, 0x918), i * 8);
            int b = (int)U32AT(his, 0x468);
            float a0[3], a1[3], b0[3], b1[3];
            if (b < 0 || b >= BONES)
                continue;
            Ends(his, b0, b1);
            for (side = 0; side < 2 && limb[side]; side++)
            {
                Ends(limb[side], a0, a1);
                if (Apart(a0, a1, b0, b1) < Thick[b] * F32AT(him, 0x410) + 5 * F32AT(f->who, 0x410))
                {
                    if (waits && him == f->foe && b != f->bone && (f->nearest < NEARLY || Arm(b)))
                        Brushes(f, limb[side], b + 1);
                    else
                        Touched(f, him, limb[side], b + 1, at, 0);
                }
            }
        }
    }
}

/* the limb goes where the clip has it whatever stands in its way, twelve centimetres a step: who is in it for a few steps, his guard up before his face, would fly across the room (SEEN: ten metres a
   second, five metres far; on the leg of an ogre three metres high). No part of him goes faster than this meanwhile */
static void Calmed(BYTE *him, float most)
{
    int n = (int)U32AT(him, 0x910), i, j, k;
    for (i = 0; i < n && i < 64; i++)
    {
        BYTE *part = PTRAT(PTRAT(him, 0x918), i * 8);
        for (j = 0; j < 4; j++)
        {
            float *now = (float *)(part + 0x120 + j * 12), *was = (float *)(part + 0x150 + j * 12), x = now[0] - was[0], y = now[1] - was[1], z = now[2] - was[2], had = sqrtf(x * x + y * y + z * z) * STEPS;
            if (had > most)
                for (k = 0; k < 3; k++)
                    was[k] = now[k] - (now[k] - was[k]) * most / had;
        }
    }
}

/* what he holds goes with his hands wherever the clip has them, and has its weight: a shield between the two lifted the other one over his head (SEEN: the hips a metre and seventy high, three and a half
   metres far). While the clip plays the trunk of nobody round him goes up faster than a man rises, nor along faster than a man runs */
static void Kept(BYTE *him)
{
    int n = (int)U32AT(him, 0x910), i, j;
    for (i = 0; i < n && i < 64; i++)
    {
        BYTE *part = PTRAT(PTRAT(him, 0x918), i * 8);
        if (!Trunk((int)U32AT(part, 0x468)))
            continue;
        for (j = 0; j < 4; j++)
        {
            float *now = (float *)(part + 0x120 + j * 12), *was = (float *)(part + 0x150 + j * 12), x = now[0] - was[0], z = now[2] - was[2], flat = sqrtf(x * x + z * z) * STEPS;
            if ((now[1] - was[1]) * STEPS > 180)
                was[1] = now[1] - 180 / STEPS;
            if (flat > 550)
            {
                was[0] = now[0] - x * 550 / flat;
                was[2] = now[2] - z * 550 / flat;
            }
        }
    }
}

/* it has gone by his head: what it met on its way has got the blow */
static void Grazes(Film *f)
{
    if (f->foe && f->brushed && !f->landed && (f->time * f->clip->fps >= Now(f)->moment + 0.05f * f->clip->fps || f->gone))
        Touched(f, f->foe, f->brushed, f->brushed_bone, f->time * f->clip->fps, 0);
}

static float Toward(float now, float want, float most, float step)
{
    want = want > most ? most : want < -most ? -most : want;
    return now + (want - now > step ? step : want - now < -step ? -step : want - now);
}

/* whom he fights, when he is before him and near enough: until the blow comes he turns to him and steps nearer, or back when there is no room for it */
static void Meant(Film *f, int first)
{
    static const int parts[] = {9, 8, 7, 0}, legs[] = {5, 2};
    const Clip *c = f->clip;
    const Strike *s = Now(f);
    float x, z, far_, turn = 0, step = 0, beside = 0, raise = 0, to[3], reach = s->reach * f->scale, off = 1e9f;
    BYTE *foe = first ? FoeBefore(f->who, reach + 130, 1.2f) : f->foe;
    int i, high = s->high > HIGH(c), low = s->high < LOW(c);
    if (first && !foe && f->who == PTRAT(GAME(PLAYER), 0))
        foe = (foe = StrangerBefore(f->who, reach + 60, 0.8f)) != NULL ? foe : FriendBefore(f->who, reach + 60, 0.7f);
    if (!foe || !s->bone || !Alive(foe) || f->landed || f->time * c->fps > s->moment + 0.035f * c->fps)
        return;
    f->foe = foe;
    /* one who ducks under a leg is not followed: it goes where he was */
    if (!first && Ducks(foe, f))
        return;
    /* a blow that goes high is for the head, or the highest part of him it can be lifted to; a low one for the leg that is nearer, any other for the part that is nearest to its own height */
    f->bone = -1;
    for (i = 0; i < (low ? 2 : 4) && !(high && f->bone >= 0); i++)
    {
        int bone = low ? legs[i] : parts[i];
        BYTE *part = PartOf(foe, bone);
        float a, b, d, e = 0;
        if (!part)
            continue;
        WillBe(f, part, to);
        d = low ? (to[0] - f->origin[0]) * (to[0] - f->origin[0]) + (to[2] - f->origin[2]) * (to[2] - f->origin[2]) : fabsf(to[1] - f->origin[1] - s->high * f->scale);
        if (!high && d >= off)
            continue;
        x = d;
        if (!Reaches(f, to, &a, &b, &d))
            continue;
        if (c->flags & CLIP_ASIDE)
        {
            /* by steps: he looks at him, and the middle of the fist comes to him ahead and aside */
            a = Wrap(atan2f(to[0] - f->origin[0], to[2] - f->origin[2]) - f->yaw);
            b = sqrtf((to[0] - f->origin[0]) * (to[0] - f->origin[0]) + (to[2] - f->origin[2]) * (to[2] - f->origin[2])) - f->goes[2];
            e = -f->goes[0];
        }
        else if (!Leg(s))
            /* a fist lands on him, not in him; nearer than breast to breast he does not come */
            b -= 0.7f * Thick[bone] * F32AT(foe, 0x410);
        off = x;
        turn = a;
        step = b;
        beside = e;
        raise = d;
        f->bone = bone;
    }
    if (first)
        return;
    if (f->bone < 0)
    {
        /* he lies, or is out of all reach: only towards him */
        x = F32AT(foe, 0x2C4) - f->origin[0];
        z = F32AT(foe, 0x2CC) - f->origin[2];
        far_ = sqrtf(x * x + z * z);
        turn = far_ > 15 ? Wrap(atan2f(x, z) - f->yaw) : f->aside;
        step = far_ - (reach - 6);
    }
    f->raise = raise;
    if (c->flags & CLIP_ASIDE)
    {
        f->aside = Toward(f->aside, turn, 1.4f, 0.1f);
        f->nearer = Toward(f->nearer, step, 110, 3.2f);
        f->beside = Toward(f->beside, beside, 60, 2.4f);
        return;
    }
    f->aside = Toward(f->aside, turn, 1.9f, 0.06f);
    f->nearer = step < 0 ? Toward(f->nearer, step, 85, 1.9f) : Toward(f->nearer, step, 75, 1.9f);
}

/* the blow has gone by: the next one of the series is on its way */
static void NextBlow(Film *f)
{
    int i;
    if (f->now + 1 >= f->clip->strikes || f->time * f->clip->fps <= Now(f)->to + 1)
        return;
    f->now++;
    f->landed = f->gone = f->swished = f->met = f->warned = 0;
    f->brushed = NULL;
    f->nearest = 1e9f;
    f->raise = 0;
    /* light again till it strikes, as at the beginning: neither the arm that comes nor the one that goes knocks anybody about by itself */
    for (i = 0; i < BONES; i++)
        F32AT(f->part[i], 0x54) = f->weight[i] * 400;
    f->real_limb = 0;
    AtMoment(f);
    if (f->foe && !Alive(f->foe))
        f->foe = NULL;
    if (!f->foe)
        f->foe = FoeBefore(f->who, Now(f)->reach * f->scale + 130, 1.2f);
}

/* he sees a leg fly at him in good time to duck under it (eck_moves.c): a third of a second before it is there, once for a blow */
static void Warn(Film *f)
{
    const Strike *s = Now(f);
    float left = (s->moment - f->time * f->clip->fps) / f->clip->fps / f->speed, n[6] = {0};
    if (f->warned || !Leg(s) || !f->foe || left > WARNS || left < 0.05f)
        return;
    f->warned = 1;
    n[0] = left;
    n[1] = s->fells == FELLS_SWEEPS || s->high < LOW(f->clip) ? 1.0f : 0;
    if (!NetStep(f->foe, STEP_WARNED, n, NULL))
        MoveWarned(f->foe, f->who, n);
}

/* one step of the world; 0 — it is over */
static int Advance(Film *f)
{
    BYTE *who = f->who;
    DWORD now = SIM_NOW();
    float passed = (now - f->last) * 0.001f, off[3], d;
    int k;
    f->last = now;
    if (U32AT(who, 0xDF4) != 0x20 || U32AT(who, 0x9B8) != HANDS_SLOT)
    {
        /* struck down, dead, put somewhere: the game has taken him back */
        End(f, FILM_BROKEN, 0);
        return 0;
    }
    if (who[0x12EE])
    {
        /* a blow pushes him (FUN_100158870: to +0xA30): a hard one ends it, a light one he does not mind */
        for (k = 0; k < 3; k++)
            off[k] = F32AT(who, 0xA30 + k * 4) - F32AT(who, 0xBE8 + k * 4);
        who[0x12EE] = 0;
        if (off[0] * off[0] + off[2] * off[2] > 55 * 55 * F32AT(who, 0x410) * F32AT(who, 0x410))
        {
            Log("motion %X: a blow", f->clip->id);
            End(f, FILM_BROKEN, 1);
            who[0x12EE] = 1;
            for (k = 0; k < 3; k++)
                F32AT(who, 0xA30 + k * 4) = F32AT(who, 0xBE8 + k * 4) + off[k];
            return 0;
        }
    }
    if (f->posed)
    {
        /* something holds the body off the clip's way (a wall, a door, somebody): the clip goes on from there; when it is held far off, it ends */
        for (k = 0; k < 3; k++)
            off[k] = F32AT(who, 0x2C4 + k * 4) - f->place[k];
        d = sqrtf(off[0] * off[0] + off[2] * off[2]);
        if (d > 40 || fabsf(off[1]) > 60)
        {
            Log("motion %X is held %.0f %.0f cm off", f->clip->id, d, off[1]);
            End(f, FILM_BROKEN, 1);
            return 0;
        }
        if (d > 0.5f && (f->hit < 0 || (f->clip->strikes > 1 && f->hit > 0.4f)))
        {
            /* (a wall keeps him off; a man he runs into, only a little: he is light meanwhile). Not at a jerk: a blade that struck him, light as he is, threw him a quarter of a metre in two steps */
            float by = min(0.5f, (f->clip->flags & CLIP_LIES ? 4 : 1.6f) / d);
            f->origin[0] += off[0] * by;
            f->origin[2] += off[2] * by;
        }
        Touches(f);
        Grazes(f);
        if (!f->landed && f->brushed && f->foe)
            Calmed(f->foe, 300);
        for (k = 0; k < f->met && f->hit < 0.35f; k++)
            Calmed(f->who_met[k], MotionFelled(f->who_met[k]) ? 650.0f : 350.0f);
        for (k = 0; k < f->around; k++)
            if (!FilmOf(f->who_around[k]))
                Kept(f->who_around[k]);
    }
    if (f->hit >= 0)
    {
        /* what it has met holds the whole movement up for a moment; he is thrown back a little himself */
        float fade = expf(-passed / 0.12f);
        f->time += passed * f->speed * (0.25f + 0.75f * Smooth(f->hit / 0.12f));
        f->hit += passed;
        for (k = 0; k < 3; k += 2)
        {
            f->origin[k] += f->back[k] * passed;
            f->foot[k] += f->back[k] * passed;
            f->back[k] *= fade;
        }
    }
    else
        f->time += passed * f->speed;
    f->real += passed;
    /* past the frames it strikes in the limb is a leg again that knocks nobody down by itself */
    if (!f->landed && f->real_limb && f->time * f->clip->fps > Now(f)->to)
        Weigh(f, 0);
    NextBlow(f);
    Warn(f);
    if (f->time * f->clip->fps >= f->clip->frames - 1)
    {
        End(f, FILM_DONE, 1);
        return 0;
    }
    Meant(f, 0);
    if (Below(who, (float *)(who + 0x2C4), &d))
    {
        /* up a step, down a slope: not at a jerk; what lies over his knees is no floor */
        d -= f->origin[1];
        if (fabsf(d) < 45)
            f->origin[1] += d > 1.5f ? 1.5f : d < -1.5f ? -1.5f : d;
    }
    Pose(f);
    ((void (*)(BYTE *, float *, float))GAME(0x162740))(who, (float *)(who + 0x2C4), 0);
    F32AT(who, 0x12B0) = 1;
    return 1;
}

/* everything of him has its weight again. SEEN in a game together (0.9.80): the foe of a kick was made anew in the middle of it (he had put something on), the step failed, the movement was
   forgotten and the body of the one who kicked stayed four hundred times too light: from then on his weapon struck next to nothing */
static void Weighs(Film *f)
{
    int b;
    __try
    {
        for (b = 0; b < BONES; b++)
            if (f->part[b] && f->weight[b] > 0 && PTRAT(f->part[b], 0x420) == f->who)
                F32AT(f->part[b], 0x54) = f->weight[b];
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        /* (he is gone with the level) */
    }
}

static void Drop(Film *f)
{
    if (f->order)
    {
        Weighs(f);
        g_ends[f->order & 255] = (DWORD)f->order << 2 | FILM_BROKEN;
        f->order = 0;
        InterlockedDecrement(&g_playing);
    }
}

/* 0 — it would come to nothing now: there is no such clip, he lies and it is for one who stands, he plays one already; reach — nor without a foe the blow is for */
int MotionFits(BYTE *who, DWORD id, int reach)
{
    Clip *c = ClipOf(id, 0);
    BYTE *foe;
    if (!g_on || !c || FilmOf(who) || Stands(who) == ((c->flags & CLIP_LIES) != 0))
        return 0;
    if (!reach || !c->strikes)
        return 1;
    /* (he comes up to 75 cm nearer in it; over one who lies nobody strikes) */
    foe = FoeBefore(who, c->strike[0].reach * F32AT(who, 0x410) + 75, 1.2f);
    return foe && !(U32AT(foe, 0xDF4) & 0xA00) && !MotionRises(foe);
}

/* how far before him the first blow of a clip goes by, for one of his size; 0 — it has none */
float MotionReach(BYTE *who, DWORD id)
{
    Clip *c = ClipOf(id, 0);
    return c && c->strikes ? c->strike[0].reach * F32AT(who, 0x410) : 0;
}

LONG MotionPlay(BYTE *who, DWORD id, float speed, int mirrored)
{
    Clip *c = ClipOf(id, mirrored);
    Film *f = NULL;
    float leg = 0, front[3], q[4], heading[4], back[4], *first;
    int i, n, found = 0;
    if (!g_on || !c || !Alive(who) || FilmOf(who) || !who[0x4C8] || (n = (int)U32AT(who, 0x910)) < BONES || n > 64)
        return 0;
    if (Stands(who) == ((c->flags & CLIP_LIES) != 0))
    {
        Log("motion %X is for one who %s", id, c->flags & CLIP_LIES ? "lies" : "stands");
        return 0;
    }
    for (i = 0; i < MAX_FILMS && !f; i++)
    {
        /* one whose body has not made a step for long is gone with his level */
        if (g_films[i].order && SIM_NOW() - g_films[i].last > 1500)
            Drop(&g_films[i]);
        if (!g_films[i].order)
            f = &g_films[i];
    }
    if (!f)
        return 0;
    memset(f, 0, sizeof *f);
    for (i = 0; i < n; i++)
    {
        BYTE *part = PTRAT(PTRAT(who, 0x918), i * 8), *up = PTRAT(part, 0x428);
        int b = (int)U32AT(part, 0x468), p = up ? (int)U32AT(up, 0x468) : -1;
        if (b < 0 || b >= BONES)
            continue;
        if (f->part[b] || p >= BONES || (b != 0 && (p < 0 || !f->part[p])))
            return 0;
        f->part[b] = part;
        f->parent[b] = b == 0 ? -1 : p;
        OfRows((float *)(part + 0x2A0), f->turn0[b]);
        found++;
    }
    if (found != BONES)
        return 0;
    /* 2, 3 — the shin and the foot of the right leg (the numbers of the bones less one) */
    for (i = 2; i <= 3; i++)
        leg += sqrtf(F32AT(f->part[i], 0x300) * F32AT(f->part[i], 0x300) + F32AT(f->part[i], 0x304) * F32AT(f->part[i], 0x304) + F32AT(f->part[i], 0x308) * F32AT(f->part[i], 0x308));
    f->who = who;
    f->clip = c;
    f->scale = leg / c->leg;
    f->speed = speed > 0.05f ? speed : 1;
    f->last = SIM_NOW();
    memcpy(f->place0, who + 0x2C4, 12);
    first = (float *)c->data;
    if (c->flags & CLIP_LIES)
    {
        /* his head shows where the clip's lies: behind him; the clip's feet are where he looks */
        float *head = (float *)(f->part[9] + 0x2C4), s[4], twist;
        front[0] = f->place0[0] - head[0];
        front[2] = f->place0[2] - head[2];
        f->yaw = atan2f(front[0], front[2]);
        heading[0] = heading[2] = 0;
        heading[1] = sinf(f->yaw / 2);
        heading[3] = cosf(f->yaw / 2);
        Mul(heading, first + 3, q);
        q[0] = -q[0];
        q[1] = -q[1];
        q[2] = -q[2];
        Mul(f->turn0[0], q, back);          /* from the clip's first pose to his: how much of it goes round the line of the back */
        s[0] = sinf(f->yaw);
        s[2] = cosf(f->yaw);
        twist = back[0] * s[0] + back[2] * s[2];
        f->roll = Wrap(2 * atan2f(twist, back[3]));
        f->in = 0.45f;
        U32AT(who, 0xDF4) = 0;
        if (!((char (*)(BYTE *, int, DWORD))GAME(0x179E40))(who, HANDS_SLOT, id))
        {
            U32AT(who, 0xDF4) = 0x200;
            return 0;
        }
        if (!Below(who, f->place0, &f->origin[1]))
            f->origin[1] = f->place0[1] - 12 * f->scale;
    }
    else
    {
        f->yaw = atan2f(F32AT(who, 0xA48), F32AT(who, 0xA50));
        f->in = 0.16f;
        if (!((char (*)(BYTE *, int, DWORD))GAME(0x179E40))(who, HANDS_SLOT, id))
            return 0;
        if (!Below(who, f->place0, &f->origin[1]))
            f->origin[1] = F32AT(who, 0xAE0);
    }
    /* how he moves now: the points a step ago less those of two steps ago */
    for (i = 0; i < 3; i++)
        f->slide[i] = (F32AT(who, 0x120 + i * 4) - F32AT(who, 0x150 + i * 4)) * STEPS;
    f->origin[0] = f->place0[0];
    f->origin[2] = f->place0[2];
    f->nearest = 1e9f;
    f->hit = -1;
    if (c->strikes)
    {
        float far_ = 0;
        for (i = 0; i < c->strikes; i++)
            far_ = max(far_, c->strike[i].reach);
        f->around = PeopleNear(who, far_ * f->scale + 150, f->who_around, MAX_MET);
        AtMoment(f);
        Meant(f, 1);
    }
    /* his body gives way to others while it turns, and so does the limb till it strikes (the contacts share a push by +0x54, one through the mass) */
    for (i = 0; i < BONES; i++)
    {
        f->weight[i] = F32AT(f->part[i], 0x54);
        F32AT(f->part[i], 0x54) = f->weight[i] * 400;
    }
    who[0x12EE] = 0;
    f->order = InterlockedIncrement(&g_order) & 0x0FFFFFFF;
    InterlockedIncrement(&g_playing);
    Log("motion %X begins yaw %.2f scale %.2f roll %.2f run %.0f %.0f foe %s", id, f->yaw, f->scale, f->roll, f->slide[0], f->slide[2], f->foe ? "yes" : "no");
    return f->order;
}

/* 1 — one who fell has come down (he is about to rise by the game's own movement): his pelvis is near the floor, or his trunk lies on something and moves no
   more */
int MotionDown(BYTE *who)
{
    float floor_, high = F32AT(who, 0x2C8), size = F32AT(who, 0x410), falls = (F32AT(who, 0x124) - F32AT(who, 0x154)) * STEPS;
    if (!g_on || !Below(who, (float *)(who + 0x2C4), &floor_))
        return 0;
    high -= floor_;
    /* (+0x2B0 — how much the pelvis' own «up» looks up) */
    return high < 30 * size || (high < 55 * size && F32AT(who, 0x2B0) < 0.45f && falls > -90);
}

/* the part of a body with this bone (from 0: 9 — the head) */
BYTE *MotionPart(BYTE *who, int bone) { return PartOf(who, bone); }

/* how the fronts of his hips and his chest look up (their own forward, the third row of the matrix): 2 — he lies on his back, -2 — on his belly */
static float FaceUp(BYTE *who)
{
    float up = F32AT(who, 0x2BC);
    int n = (int)U32AT(who, 0x910), i;
    for (i = 0; i < n && i < 64; i++)
    {
        BYTE *part = PTRAT(PTRAT(who, 0x918), i * 8);
        if (U32AT(part, 0x468) == 8)
            up += F32AT(part, 0x2BC);
    }
    return up;
}

int MotionOnBack(BYTE *who) { return FaceUp(who) > 0.9f; }
int MotionOnBelly(BYTE *who) { return FaceUp(who) < -0.9f; }

int MotionLed(BYTE *who) { return g_playing && FilmOf(who) != NULL; }

/* 1 — a movement of ours is raising him from the floor */
int MotionRises(BYTE *who)
{
    Film *f = g_playing ? FilmOf(who) : NULL;
    return f && (f->clip->flags & (CLIP_LIES | CLIP_DOWN)) == CLIP_LIES;
}

/* 1 — he ducks: a leg that flies high goes over him */
int MotionEvades(BYTE *who)
{
    Film *f = g_playing ? FilmOf(who) : NULL;
    return f ? (f->clip->flags & CLIP_EVADES) != 0 : (NetPosture(who) & POSTURE_EVADES) != 0;
}

/* 1 — a movement of ours with a blow in it leads him, and the blow has not gone by yet; to — whom it is for (may be nobody) */
int MotionStrikes(BYTE *who, BYTE **to)
{
    Film *f = g_playing ? FilmOf(who) : NULL;
    *to = f ? f->foe : NULL;
    return f && f->clip->strikes && f->time * f->clip->fps < f->clip->strike[f->clip->strikes - 1].to;
}

/* the movement he is in ends for another one, when it has only just begun (the first click of two): 1 — it did */
int MotionGiveWay(BYTE *who, float seconds)
{
    Film *f = g_playing ? FilmOf(who) : NULL;
    if (!f || f->real > seconds || f->hit >= 0)
        return 0;
    End(f, FILM_BROKEN, 1);
    return 1;
}

/* power — how much of the strength of the blocks the blow has */
int MotionLook(LONG order, BYTE **touched, float at[3], float *power)
{
    int i;
    for (i = 0; i < MAX_FILMS; i++)
        if (g_films[i].order == order)
        {
            Film *f = &g_films[i];
            if (f->told < f->touched)
            {
                *touched = f->who_touched[f->told];
                *power = f->power_touched[f->told];
                memcpy(at, f->where_touched[f->told++], 12);
                return FILM_TOUCHED;
            }
            return FILM_PLAYS;
        }
    return g_ends[order & 255] >> 2 == (DWORD)order ? (int)(g_ends[order & 255] & 3) : FILM_BROKEN;
}

void MotionsForget(void)
{
    int i;
    /* the strength of those who have been struck off their feet goes back to them: nobody else would give it back (the game does for one who comes to himself, the mark 0x20) */
    for (i = 0; i < FELLED; i++)
        __try
        {
            BYTE *who = g_felled[i].who;
            if (who && PTRAT(who, 0) == GAME(0x31B4C8) && !(U32AT(who, 0xDF4) & 0x800) && !(U32AT(who, 0xDF8) & 0x30) && F32AT(who, 0x590) < g_felled[i].was)
                F32AT(who, 0x590) = g_felled[i].was;
        }
        __except (EXCEPTION_EXECUTE_HANDLER)
        {
            /* (he is gone with the level) */
        }
    memset(g_steady, 0, sizeof g_steady);
    memset(g_felled, 0, sizeof g_felled);
    memset(g_guards, 0, sizeof g_guards);
    for (i = 0; i < MAX_FILMS; i++)
        Drop(&g_films[i]);
}

static int Without(BYTE **list, int n, const BYTE *who)
{
    int i, k = 0;
    for (i = 0; i < n; i++)
        if (list[i] != who)
            list[k++] = list[i];
    return k;
}

/* he is taken out of the level: nothing plays on him, and nobody's blow is for him any more */
void MotionsGone(const BYTE *who)
{
    int i, k;
    for (i = 0; i < FELLED; i++)
        if (g_felled[i].who == who)
            g_felled[i].who = NULL;
    for (i = 0; i < STEADIES; i++)
        if (g_steady[i].who == who)
            g_steady[i].who = NULL;
    for (i = 0; i < MAX_GUARDS; i++)
        if (g_guards[i].who == who)
            memset(&g_guards[i], 0, sizeof g_guards[i]);
    for (i = 0; i < MAX_FILMS; i++)
    {
        Film *f = &g_films[i];
        if (!f->order)
            continue;
        if (f->who == who)
        {
            Drop(f);
            continue;
        }
        if (f->foe == who)
        {
            f->foe = NULL;
            f->brushed = NULL;
            f->bone = -1;
        }
        f->met = Without(f->who_met, f->met, who);
        f->around = Without(f->who_around, f->around, who);
        for (k = f->told; k < f->touched; k++)
            if (f->who_touched[k] == who)
            {
                f->touched--;
                memmove(&f->who_touched[k], &f->who_touched[k + 1], (f->touched - k) * sizeof f->who_touched[0]);
                memmove(&f->power_touched[k], &f->power_touched[k + 1], (f->touched - k) * sizeof f->power_touched[0]);
                memmove(f->where_touched[k], f->where_touched[k + 1], (f->touched - k) * sizeof f->where_touched[0]);
                k--;
            }
    }
}

/* ------------------------------------------------------------------ his hands before him (0.9.77) */

/* The rest of him is led by the game — he walks, turns, looks round — and his arms are held as a clip has them, towards where he looks. The game's muscles do it: his own step works out the pose —
   for every part its rows and place (+0x4F0) — and out of that where each joint shall be in the part before it (0x1760F0: the joint's +0x4C, and the same as four shares of that part's points,
   +0x5A0 of the part); by those the joints pull him there (0x15DA80), twenty times a step. The arms get theirs from here, after his step. So a blow still moves them */

/* for so many milliseconds from now; 0 — there is no such clip */
int MotionGuard(BYTE *who, DWORD id, int ms)
{
    Clip *c = ClipOf(id, 0);
    int i, free_ = -1;
    if (!g_on || !c)
        return 0;
    for (i = 0; i < MAX_GUARDS; i++)
        if (g_guards[i].who == who)
            break;
        else if (free_ < 0 && !g_guards[i].who)
            free_ = i;
    if (i == MAX_GUARDS)
    {
        if (free_ < 0 || ms <= 0)
            return 0;
        i = free_;
        memset(&g_guards[i], 0, sizeof g_guards[i]);
        g_guards[i].last = SIM_NOW();
        g_guards[i].who = who;
        g_guarded = 1;
        Log("guard up who %u", (DWORD)(ULONG_PTR)who);
    }
    g_guards[i].clip = c;
    g_guards[i].until = SIM_NOW() + ms;
    return 1;
}

/* how far his hands are up, 0…1 */
float MotionGuarded(BYTE *who)
{
    int i;
    for (i = 0; i < MAX_GUARDS; i++)
        if (g_guards[i].who == who)
            return g_guards[i].shut;
    return g_guarded || NetWanted() ? (NetPosture(who) & POSTURE_GUARDS ? 1.0f : 0) : 0;
}

/* after his own step */
static void Guards(BYTE *who)
{
    static const int arms[] = {10, 11, 12, 13, 14, 15, 16, 17};     /* the shoulders before the arms before the hands */
    int i, k, n;
    DWORD now;
    float heading[4], yaw, w, *body[BONES];
    const float *one, *two;
    for (i = 0; i < MAX_GUARDS && g_guards[i].who != who; i++)
        ;
    if (i == MAX_GUARDS)
        return;
    now = SIM_NOW();
    w = (now - g_guards[i].last) * 0.001f;
    g_guards[i].last = now;
    /* (a blow of his own, a fall, a movement of ours: the hands are wanted elsewhere) */
    k = (int)(g_guards[i].until - now) > 0 && !(U32AT(who, 0xDF4) & 0xB22) && !FilmOf(who) && Alive(who);
    g_guards[i].shut = k ? min(1, g_guards[i].shut + w / 0.11f) : max(0, g_guards[i].shut - w / ((U32AT(who, 0xDF4) & 0x22) ? 0.07f : 0.2f));
    g_guards[i].at += w;
    if (g_guards[i].shut <= 0 && !k)
    {
        g_guards[i].who = NULL;
        for (k = 0; k < MAX_GUARDS && !g_guards[k].who; k++)
            ;
        g_guarded = k < MAX_GUARDS;
        return;
    }
    if ((n = (int)U32AT(who, 0x910)) < BONES || n > 64)
        return;
    memset(body, 0, sizeof body);
    for (k = 0; k < n; k++)
    {
        BYTE *part = PTRAT(PTRAT(who, 0x918), k * 8);
        DWORD b = U32AT(part, 0x468);
        if (b < BONES)
            body[b] = (float *)part;
    }
    for (k = 0; k < BONES; k++)
        if (!body[k])
            return;
    /* the clip goes round and round: he breathes */
    yaw = fmodf(g_guards[i].at * g_guards[i].clip->fps, (float)(2 * g_guards[i].clip->frames - 2));
    yaw = yaw > g_guards[i].clip->frames - 1 ? 2 * g_guards[i].clip->frames - 2 - yaw : yaw;
    k = min((int)yaw, g_guards[i].clip->frames - 2);
    one = g_guards[i].clip->data + (size_t)k * FRAME;
    two = one + FRAME;
    w = yaw - k;
    yaw = atan2f(F32AT(who, 0xA48), F32AT(who, 0xA50));
    heading[0] = heading[2] = 0;
    heading[1] = sinf(yaw / 2);
    heading[3] = cosf(yaw / 2);
    for (k = 0; k < 8; k++)
    {
        BYTE *part = (BYTE *)body[arms[k]], *up = PTRAT(part, 0x428);
        float q[4], had[4], place[3], in[9], *to = (float *)(part + 0x4F0);
        int j;
        if (!up || !PTRAT(part, 0x320) || !PTRAT(part, 0x5A0))
            return;
        Between(one + 3 + arms[k] * 4, two + 3 + arms[k] * 4, w, q);
        Mul(heading, q, q);
        OfRows(to, had);
        Between(had, q, Smooth(g_guards[i].shut), q);
        Rows(q, to);
        /* where it hangs on the part before it, which has its place already */
        Turned((float *)(part + 0x300), (float *)(up + 0x4F0), place);
        for (j = 0; j < 3; j++)
            to[9 + j] = place[j] + F32AT(up, 0x514 + j * 4);
        /* and the same for its joints: how it is turned in the axes of that part */
        for (j = 0; j < 9; j++)
        {
            const float *mine = to + j / 3 * 3, *his = (float *)(up + 0x4F0) + j % 3 * 3;
            in[j] = mine[0] * his[0] + mine[1] * his[1] + mine[2] * his[2];
        }
        for (j = 0; j < (int)U32AT(part, 0x31C) && j < 16; j++)
        {
            BYTE *joint = PTRAT(part, 0x320) + (size_t)j * 0x68;
            int h, c;
            if (!(U32AT(joint, 0x38) & 0x10000) || !(F32AT(joint, 0x20) > 0.01f) || PTRAT(joint, 0x30) != up)
                continue;
            for (c = 0; c < 3; c++)
                for (place[c] = 0, h = 0; h < 4; h++)
                    place[c] += F32AT(joint, h * 4) * F32AT(part, 0x58 + h * 12 + c * 4);
            Turned(place, in, place);
            for (c = 0; c < 3; c++)
                place[c] += F32AT(part, 0x300 + c * 4);
            memcpy(joint + 0x4C, place, 12);
            ((void (*)(float *, const float *, const float *))GAME(0x1CAF0))((float *)(PTRAT(part, 0x5A0) + (size_t)j * 0x10), place, (float *)(up + 0x58));
        }
    }
}

/* ------------------------------------------------------------------ in the place of the game's functions */

/* the end of a step of a character: what his weapons have met is counted (+0xC18) */
static void OnBlows(BYTE *who, int step)
{
    int met = U32AT(who, 0xC18) != 0;
    Shield shield = {NULL, 0};
    if (met)
        __try
        {
            if (NetBlow(who))
                U32AT(who, 0xC18) = 0;
        }
        __except (EXCEPTION_EXECUTE_HANDLER)
        {
            Log("net fault blow");
            U32AT(who, 0xC18) = 0;
        }
    /* one who holds his hands before him gets less of it: the game counts a blow by what is left of it here (+0x1298 — so much of every blow is lost on him) */
    if (met && U32AT(who, 0xC18))
        __try
        {
            ShieldUp(who, &shield);
        }
        __except (EXCEPTION_EXECUTE_HANDLER)
        {
            Log("motion fault shield");
            shield.him = NULL;
        }
    ((BlowsFn)GAME(0x1592D0))(who, step);
    ShieldDown(&shield);
    if (met)
        NetBlowDone(who);
}

static void OnStep(BYTE *who)
{
    /* on his way out of the level (the thread that draws takes him away when it can): his mind would put him back among those who stand in it. One who falls where there is no floor has the same mark, and his steps
       go on: in them the game counts how long he falls, and takes him for dead at the end of it (FUN_100168bc0; SEEN: without them he fell for ever) */
    if ((U32AT(who, 8) & 0x80000) && U32AT(who, 0x11A4) != 2 && U32AT(who, 0x11A4) != 3)
        return;
    if (PuppetStep(who))
        return;
    if (g_playing)
    {
        __try
        {
            Film *f = FilmOf(who);
            if (f && Advance(f))
                return;
        }
        __except (EXCEPTION_EXECUTE_HANDLER)
        {
            Log("motion fault step");
            MotionsForget();
        }
    }
    Falls(who);
    if (!Steadied(who))
        ((StepFn)GAME(0x169200))(who);
    if (g_guarded)
        __try
        {
            Guards(who);
        }
        __except (EXCEPTION_EXECUTE_HANDLER)
        {
            Log("motion fault guard");
            memset(g_guards, 0, sizeof g_guards);
            g_guarded = 0;
        }
}

/* the four points of a part drawn to where they are to be: from where they were a step ago (was) no farther than so many centimetres, and only a share of what their own flight (now) lacks of
   that: so nothing gathers speed on the way back */
static void Drawn(float now[4][3], float was[4][3], float to[4][3], float grip, float most)
{
    float a[3] = {0, 0, 0}, far_ = 0, share;
    int k, i;
    for (k = 0; k < 4; k++)
    {
        float x = to[k][0] - was[k][0], y = to[k][1] - was[k][1], z = to[k][2] - was[k][2];
        far_ = max(far_, x * x + y * y + z * z);
    }
    far_ = sqrtf(far_);
    share = far_ > most ? most / far_ : 1;
    for (k = 0; k < 4; k++)
        for (i = 0; i < 3; i++)
        {
            now[k][i] += (was[k][i] + (to[k][i] - was[k][i]) * share - now[k][i]) * grip;
            a[i] += now[k][i] / 4;
        }
    /* they stay as far from their middle as they are in the part */
    for (k = 0; k < 4; k++)
    {
        float b[3] = {0, 0, 0}, n = 0, m = 0;
        int j;
        for (j = 0; j < 4; j++)
            for (i = 0; i < 3; i++)
                b[i] += to[j][i] / 4;
        for (i = 0; i < 3; i++)
        {
            n += (now[k][i] - a[i]) * (now[k][i] - a[i]);
            m += (to[k][i] - b[i]) * (to[k][i] - b[i]);
        }
        n = n > 1e-6f ? sqrtf(m / n) : 1;
        for (i = 0; i < 3; i++)
            now[k][i] = a[i] + (now[k][i] - a[i]) * n;
    }
}

static void OnMove(BYTE *part, int step)
{
    ((PartFn)GAME(0x151580))(part, step);
    PuppetMove(part);
    ThingMoved(part);
    if (g_playing && (int)U32AT(part, 0x468) >= 0 && (U32AT(part, 8) & 0x40) == 0)
    {
        Film *f = FilmOf(PTRAT(part, 0x580));
        DWORD b = U32AT(part, 0x468);
        if (f && f->posed && b < BONES)
        {
            float most = 0, grip = Grip(f, (int)b, &most);
            if (grip >= 1)
                memcpy(part + 0xF0, f->pose[b], 48);
            else if (grip > 0)
                Drawn((float (*)[3])(part + 0xF0), (float (*)[3])(part + 0x120), f->pose[b], grip, most);
        }
    }
}

/* the joints alone hold him together: the game's own (the feet that stay where they stand, the muscles of the arms) would pull him out of the clip */
static void OnHold(BYTE *part, int turn)
{
    if (PuppetHolds(part))
    {
        ((PartFn)GAME(0x89D80))(part, turn);
        return;
    }
    if (g_playing)
    {
        Film *f = FilmOf(PTRAT(part, 0x580));
        if (f && f->posed)
        {
            ((PartFn)GAME(0x89D80))(part, turn);
            return;
        }
    }
    ((PartFn)GAME(0x15DA80))(part, turn);
}

/* called from the module's thread; 1 — bodies can be led: by clips, by what comes over the network */
int MotionsStart(BYTE *image, const wchar_t *dir)
{
    static void *const ours[] = {(void *)OnStep, (void *)OnMove, (void *)OnMove, (void *)OnHold, (void *)OnHold, (void *)OnBlows};
    static int asked, clips = -1;
    int i;
    DWORD old;
    if (asked)
        return g_on;
    if (clips < 0)
        clips = Load(dir);
    /* (without clips there is nothing to do till a game together begins: that may be later, out of the menu) */
    if (!clips && !NetWanted())
        return 0;
    asked = 1;
    if (!PlacesRight(image, Places, sizeof Places / sizeof Places[0], "motions"))
        return 0;
    for (i = 0; i < (int)(sizeof Pointers / sizeof Pointers[0]); i++)
        if (PTRAT(GAME(Pointers[i].at), 0) != GAME(Pointers[i].was))
        {
            Log("motions off pointer=%lX", Pointers[i].at);
            return 0;
        }
    for (i = 0; i < (int)(sizeof Pointers / sizeof Pointers[0]); i++)
    {
        BYTE *at = GAME(Pointers[i].at);
        if (!VirtualProtect(at, 8, PAGE_READWRITE, &old))
        {
            Log("motions off protect=%lX", Pointers[i].at);
            return 0;
        }
        InterlockedExchangePointer((void *volatile *)at, ours[i]);
        VirtualProtect(at, 8, old, &old);
    }
    g_on = 1;
    Log("motions on clips=%d", g_clip_count);
    return 1;
}
