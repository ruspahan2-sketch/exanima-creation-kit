/*
 * Flags and curtains: the cloth that hangs in a level, not what people wear.
 *
 * Every copy of the game swings them by itself, and whoever walks through one walks through it in every game, by his led body. But a flag is a thing of chance: the body goes a little otherwise, a little later, and the
 * cloth falls to the other side of a shoulder. SEEN (the user's point 116): for the seconds after somebody has gone through a flag it hung up to forty centimetres elsewhere in the other game, each had one of its own.
 *
 * So it is with a flag as with any other thing: whoever goes through it leads it. While it swings his game tells the others where its points are, some fifteen times a second, and they see it there at the moment of his
 * world they see him in. When it has come to rest in his game that is told once more, so that nobody misses it, and from then on it is nobody's. Who touches it while another does so too has it when the other has left it.
 *
 * What a shape is: four bytes a point, ten bits each way within the box the cloth is in (a flag of two metres to a fifth of a centimetre). One packet holds 288 points. The flags of the first levels have 210 and 228;
 * those of exanima06 have 613: of such a one every second or third point is told, and the game's own step draws the others after them, as it draws a flag after the nails it hangs on.
 *
 * The places (the table of the cloth 0x30DB98, a step of the world FUN_100080cd0): +0x158 — it meets a body; +0xE0 — the end of its step: what has been worked out (+0xD8) becomes what is (+0xE0), and that what was
 * (+0xE8). +0x78 — how many points, sixteen bytes each; +8 — bit 0: it sleeps; +0x14 — for so many steps it does not fall asleep; +0x1B0 — bit 0: somebody wears it; +0x1EC — how hard something rubs against it.
 */
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <math.h>
#include <stdlib.h>
#include <string.h>
#include "eck_net.h"

#define CLOTH 0x30DB98
#define MOST_SHEETS 256         /* of a level: thirty-nine hang in exanima06 */
#define MOST_POINTS 1024
#define TRACKS 12               /* so many are led at once */
#define TRACK 8
#define EVERY 66                /* milliseconds: a word of the same cloth, a word of any */
#define BETWEEN 50
#define TOUCHING 150            /* so long after the last touch it is still touched */
#define SWINGS 8000             /* so long after it it is told of at most: where a wind goes a flag never comes to rest */
#define SILENT 1500             /* nothing has been heard of it for so long: it swings by itself again */
#define FAR_OFF 5000.0f         /* centimetres: nobody sees a flag from there */

static const Site Places[] = {
    {"SheetMeets", 0xDF7C0, 24, "53 57 56 41 54 41 55 41 56 41 57 48 8D A4 24 70 FD FF FF 66 0F 7F B4 24"},
    {"SheetTurns", 0xE4BE0, 24, "53 56 48 8D 64 24 D8 48 89 CB 89 D6 83 7B 14 01 7F 43 4C 63 43 78 49 C1"},
    {"SheetWakes", 0xE4C70, 17, "48 89 C8 3B 50 14 7E 08 89 50 14 83 60 08 F6 90 C3"},
};

typedef void (*MeetsFn)(BYTE *cloth, BYTE *body);
typedef void (*TurnsFn)(BYTE *cloth, DWORD step);
typedef void (*WakesFn)(BYTE *cloth, int steps);

/* the marks of a word: he who leads it touches it; it is the last one; it sleeps in his game */
enum { S_TOUCHED = 1, S_LAST = 2, S_RESTS = 4 };

#pragma pack(push, 1)
typedef struct { float place[3]; WORD points, told, turn; BYTE marks, rest; float low[3], size[3]; } Drape;    /* place — of what it hangs on: the same number in every copy; then `told` points of its `points` */
#pragma pack(pop)

#define TOLD_AT_ONCE ((SHOT_PACKET - 5 - (int)sizeof(Drape)) / 4)

typedef struct
{
    BYTE *cloth;
    float place[3];
    int points, by, track;          /* by — who leads it, -1 — nobody; track — -1: none */
    WORD turn, over;                /* how many times the lead has changed hands; which of the leads was the last to end, */
    int over_by;                    /* and whose it was: a late word of it means nothing */
    BYTE touched_there, told, blend;
    DWORD touched, at, heard;       /* the last touch here, the last word from here (both by the clock of the world); the last word from there (by the computer's) */
} Sheet;

typedef struct
{
    int sheet;                      /* whose; -1 — free */
    unsigned count;
    DWORD time[TRACK];
    int told[TRACK];
    float shape[TRACK][TOLD_AT_ONCE][3];
    int ends, rests;                /* the last word is here */
    DWORD end_time;
    float end[MOST_POINTS][3];
} Track;

static Sheet g_sheets[MOST_SHEETS];
static int g_sheet_count;
static Track *g_tracks;
static int g_on, g_me = -1;
static DWORD g_told_at;
static struct { double ahead; int known; } g_clock[MAX_PLAYERS];       /* how far his clock is ahead of this one, for one whose body is not here */

/* ------------------------------------------------------------------ which one it is */

static int Hangs(const BYTE *cloth) { return PTRAT(cloth, 0) == GAME(CLOTH) && !(U32AT(cloth, 0x1B0) & 1) && (int)U32AT(cloth, 0x78) > 0 && U32AT(cloth, 0x78) <= MOST_POINTS; }

/* what it hangs on, and where that is; NULL — it hangs on nothing */
static const float *PlaceOf(const BYTE *cloth)
{
    const BYTE *node = PTRAT(cloth, 0x18), *up = node ? PTRAT(node, 0x128) : NULL;
    return up ? (const float *)(up + 0x64) : NULL;
}

static Sheet *Known(BYTE *cloth)
{
    int i;
    for (i = 0; i < g_sheet_count; i++)
        if (g_sheets[i].cloth == cloth)
            return &g_sheets[i];
    return NULL;
}

static int Same(const float a[3], const float b[3]) { return fabsf(a[0] - b[0]) < 1 && fabsf(a[1] - b[1]) < 1 && fabsf(a[2] - b[2]) < 1; }

static void Loose(Sheet *s);

static Sheet *Of(BYTE *cloth)
{
    Sheet *s = Known(cloth);
    const float *place = PlaceOf(cloth);
    if (!place || (s && s->points == (int)U32AT(cloth, 0x78)))
        return s;
    if (s)
        Loose(s);       /* (another cloth lies in its memory by now) */
    else if (g_sheet_count == MOST_SHEETS)
        return NULL;
    else
        s = &g_sheets[g_sheet_count++];
    memset(s, 0, sizeof *s);
    s->cloth = cloth;
    memcpy(s->place, place, 12);
    s->points = (int)U32AT(cloth, 0x78);
    s->by = s->over_by = s->track = -1;
    return s;
}

/* the one another game speaks of */
static Sheet *There(const float place[3], int points)
{
    BYTE *me = NetMine(), *world = me ? PTRAT(me, 0x4D0) : NULL, *list = world ? PTRAT(world, 0x88) : NULL;
    int i, n = world ? (int)U32AT(world, 0x80) : 0;
    /* (one that is known may be no more: what lies in its memory by now is nobody's to write to) */
    for (i = 0; i < g_sheet_count; i++)
        if (g_sheets[i].points == points && Same(g_sheets[i].place, place) && Hangs(g_sheets[i].cloth) && (int)U32AT(g_sheets[i].cloth, 0x78) == points)
            return &g_sheets[i];
    for (i = 0; i < n && i < 65536; i++)
    {
        BYTE *cloth = PTRAT(list, (size_t)i * 8);
        const float *at = cloth && Hangs(cloth) && (int)U32AT(cloth, 0x78) == points ? PlaceOf(cloth) : NULL;
        if (at && Same(at, place))
            return Of(cloth);
    }
    return NULL;
}

/* ------------------------------------------------------------------ whose it is */

static void Loose(Sheet *s)
{
    if (s->track >= 0)
        g_tracks[s->track].sheet = -1;
    s->track = -1;
}

static void Over(Sheet *s)
{
    Loose(s);
    s->over = s->turn;
    s->over_by = s->by;
    s->by = -1;
    s->told = 0;
}

/* nothing is heard of it: it swings by itself till there is a word again, and be it the last one */
static void Unheard(Sheet *s)
{
    Over(s);
    s->over_by = -1;
}

/* a body that is counted here has moved against it */
static void Touched(BYTE *cloth)
{
    Sheet *s = Of(cloth);
    if (!s)
        return;
    s->touched = SIM_NOW();
    if (s->by == g_me || (s->by >= 0 && s->touched_there && GetTickCount() - s->heard < 700))
        return;
    Loose(s);
    s->by = g_me;
    s->turn++;
    s->told = 0;
    s->at = 0;
}

static void OnMeets(BYTE *cloth, BYTE *body)
{
    float was = F32AT(cloth, 0x1EC);
    ((MeetsFn)GAME(0xDF7C0))(cloth, body);
    if (F32AT(cloth, 0x1EC) <= was || !g_on || g_me < 0)
        return;
    __try
    {
        if (Hangs(cloth) && ThingsOurs(body))
            Touched(cloth);
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("cloth fault meets");
        g_on = 0;
    }
}

/* ------------------------------------------------------------------ the word goes out */

static int Written(const Sheet *s, BYTE marks, int most, BYTE *out)
{
    const float (*p)[4] = (const float (*)[4])PTRAT(s->cloth, 0xE0);
    Drape d;
    float high[3];
    int i, k;
    memcpy(d.place, s->place, 12);
    d.points = (WORD)s->points;
    d.told = (WORD)min(s->points, most);
    d.turn = s->turn;
    d.marks = marks;
    d.rest = 0;
    memcpy(d.low, p[0], 12);
    memcpy(high, p[0], 12);
    for (i = 1; i < s->points; i++)
        for (k = 0; k < 3; k++)
        {
            d.low[k] = min(d.low[k], p[i][k]);
            high[k] = max(high[k], p[i][k]);
        }
    for (k = 0; k < 3; k++)
        d.size[k] = max(high[k] - d.low[k], 0.01f);
    memcpy(out, &d, sizeof d);
    out += sizeof d;
    for (i = 0; i < d.told; i++, out += 4)
    {
        const float *at = p[i * s->points / d.told];
        DWORD w = 0;
        for (k = 0; k < 3; k++)
            w |= (DWORD)((at[k] - d.low[k]) / d.size[k] * 1023 + 0.5f) << (10 * k);
        memcpy(out, &w, 4);
    }
    return (int)sizeof d + d.told * 4;
}

/* 1 — somebody else is near enough to see it */
static int Seen(const Sheet *s)
{
    int i;
    for (i = 0; i < MAX_PLAYERS; i++)
    {
        const BYTE *who = i != g_me && NetHere(i) ? NetBody(i, OF_PLAYER, (DWORD)i) : NULL;
        if (who && fabsf(F32AT(who, 0x2C4) - F32AT(s->cloth, 0x58)) < FAR_OFF && fabsf(F32AT(who, 0x2CC) - F32AT(s->cloth, 0x60)) < FAR_OFF)
            return 1;
    }
    return 0;
}

static void Tell(Sheet *s, DWORD now)
{
    static BYTE packet[SHOT_PACKET], all[4 + sizeof(Drape) + MOST_POINTS * 4];
    int rests = U32AT(s->cloth, 8) & 1;
    if (rests || now - s->touched > SWINGS)
    {
        if (s->told)
        {
            memcpy(all, &now, 4);
            WireSay(WIRE_ALL, SAY_SHEET, all, 4 + Written(s, (BYTE)(S_LAST | (rests ? S_RESTS : 0)), MOST_POINTS, all + 4));
            if (NetTell())
                Log("cloth at %.0f %.0f %.0f is told of no more, %s", s->place[0], s->place[1], s->place[2], rests ? "it rests" : "it swings by itself");
        }
        Over(s);
        return;
    }
    if (now - s->at < EVERY || now - g_told_at < BETWEEN || !Seen(s))
        return;
    if (!s->told && NetTell())
        Log("cloth at %.0f %.0f %.0f is told of", s->place[0], s->place[1], s->place[2]);
    s->told = 1;
    s->at = g_told_at = now;
    packet[0] = OF_SHEET;
    memcpy(packet + 1, &now, 4);
    WireShot(packet, 5 + Written(s, now - s->touched <= TOUCHING ? S_TOUCHED : 0, TOLD_AT_ONCE, packet + 5));
}

/* ------------------------------------------------------------------ and comes */

/* a word of another's. The bytes it took; 0 — it is not whole */
static int Taken(int from, DWORD time, const BYTE *data, int size, int whole)
{
    Drape d;
    Sheet *s;
    Track *t;
    float (*to)[3];
    int need, i, k;
    if (size < (int)sizeof d)
        return 0;
    memcpy(&d, data, sizeof d);
    need = (int)sizeof d + d.told * 4;
    if (!d.told || d.told > d.points || d.points > MOST_POINTS || size < need || (!whole && d.told > TOLD_AT_ONCE) || (whole && d.told != d.points))
        return 0;
    if (!g_on || from < 0 || from >= MAX_PLAYERS || from == g_me || !NetHere(from) || !Sane(d.low, 3, 1e6f) || !Sane(d.size, 3, 5000) || !Sane(d.place, 3, 1e6f))
        return need;
    s = There(d.place, d.points);
    if (!s)
        return need;
    if (s->by < 0 ? from == s->over_by && d.turn == s->over : (short)(d.turn - s->turn) < 0 || (d.turn == s->turn && from > s->by))
        return need;
    if (s->by != from || d.turn != s->turn)
    {
        if (s->by != from && NetTell())
            Log("cloth at %.0f %.0f %.0f is led by %d", s->place[0], s->place[1], s->place[2], from);
        Loose(s);
        s->by = from;
        s->blend = 12;
        s->told = 0;
    }
    s->turn = d.turn;
    s->touched_there = d.marks & S_TOUCHED;
    s->heard = GetTickCount();
    for (i = 0; i < TRACKS && s->track < 0; i++)
        if (g_tracks[i].sheet < 0)
        {
            s->track = i;
            g_tracks[i].sheet = (int)(s - g_sheets);
            g_tracks[i].count = 0;
            g_tracks[i].ends = 0;
        }
    if (s->track < 0)
        return need;
    t = &g_tracks[s->track];
    if (!g_clock[from].known || fabs((double)time - SIM_NOW() - g_clock[from].ahead) > 1000)
        g_clock[from].ahead = (double)time - SIM_NOW();
    g_clock[from].ahead += ((double)time - SIM_NOW() - g_clock[from].ahead) * 0.05;
    g_clock[from].known = 1;
    if (whole)
    {
        t->ends = 1;
        t->rests = d.marks & S_RESTS;
        t->end_time = time;
        to = t->end;
    }
    else
    {
        if (t->count && (int)(time - t->time[(t->count - 1) & (TRACK - 1)]) <= 0)
            return need;
        i = t->count++ & (TRACK - 1);
        t->time[i] = time;
        t->told[i] = d.told;
        to = t->shape[i];
    }
    data += sizeof d;
    for (i = 0; i < d.told; i++, data += 4)
    {
        DWORD w;
        memcpy(&w, data, 4);
        for (k = 0; k < 3; k++)
            to[i][k] = d.low[k] + d.size[k] * (float)(w >> (10 * k) & 1023) / 1023;
    }
    ((WakesFn)GAME(0xE4C70))(s->cloth, 32);
    return need;
}

int SheetShot(int from, DWORD time, const BYTE *data, int size)
{
    int n = 0;
    __try
    {
        n = Taken(from, time, data, size, 0);
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("cloth fault shot");
        g_on = 0;
    }
    return n;
}

void SheetHeard(int from, const BYTE *data, int size)
{
    DWORD time;
    if (size < 4)
        return;
    memcpy(&time, data, 4);
    __try
    {
        Taken(from, time, data + 4, size - 4, 1);
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("cloth fault heard");
        g_on = 0;
    }
}

/* ------------------------------------------------------------------ as it hangs in his game */

/* the box it is in: by it the game looks for what touches it, and whether it is seen (the end of FUN_1000e4f10) */
static void Bounds(BYTE *cloth, const float (*p)[4], int n)
{
    float low[3], high[3], r = 0;
    int i, k;
    memcpy(low, p[0], 12);
    memcpy(high, p[0], 12);
    for (i = 1; i < n; i++)
        for (k = 0; k < 3; k++)
        {
            low[k] = min(low[k], p[i][k]);
            high[k] = max(high[k], p[i][k]);
        }
    for (k = 0; k < 3; k++)
    {
        float half = max((high[k] - low[k]) / 2, 0.0001f);
        F32AT(cloth, 0x58 + k * 4) = (high[k] + low[k]) / 2;
        F32AT(cloth, 0x68 + k * 4) = half;
        r += half * half;
    }
    F32AT(cloth, 0x64) = sqrtf(r);
}

static void Led(Sheet *s)
{
    Track *t = &g_tracks[s->track];
    BYTE *cloth = s->cloth;
    float (*p)[4] = (float (*)[4])PTRAT(cloth, 0xD8);
    double play;
    unsigned have, i, a, b;
    float u, w;
    int j, k;
    if (!NetPlay(s->by, &play))
        play = SIM_NOW() + g_clock[s->by].ahead - NetLag(s->by);
    if (t->ends && play >= t->end_time)
    {
        for (j = 0; j < s->points; j++)
            memcpy(p[j], t->end[j], 12);
        Bounds(cloth, (const float (*)[4])p, s->points);
        /* (it lies down with this very step: what is, and what was, are made the same by the game itself) */
        if (t->rests)
            U32AT(cloth, 0x14) = 1;
        Over(s);
        return;
    }
    if ((int)U32AT(cloth, 0x14) < 8)
        U32AT(cloth, 0x14) = 8;
    if (!t->count || play < t->time[t->count < TRACK ? 0 : t->count & (TRACK - 1)])
        return;
    have = t->count < TRACK ? t->count : TRACK;
    for (i = 0; i < have && (double)t->time[(t->count - 1 - i) & (TRACK - 1)] > play; i++)
        ;
    /* (i — so many of them are still to come) */
    a = (t->count - 1 - min(i, have - 1)) & (TRACK - 1);
    b = i ? (t->count - i) & (TRACK - 1) : a;
    if (t->told[a] != t->told[b])
        a = b;
    u = t->time[b] != t->time[a] ? (float)((play - t->time[a]) / (double)(t->time[b] - t->time[a])) : 1;
    u = u < 0 ? 0 : u > 1 ? 1 : u;
    /* (from where it hung in this game it goes over within a sixth of a second; one that hung the same has nothing to go over) */
    if (s->blend == 12)
    {
        float most = 0;
        for (j = 0; j < t->told[a]; j++)
            for (k = 0; k < 3; k++)
                most = max(most, fabsf(t->shape[a][j][k] - p[j * s->points / t->told[a]][k]));
        if (most < 5)
            s->blend = 0;
    }
    w = 1 - s->blend / 13.0f;
    if (s->blend)
        s->blend--;
    for (j = 0; j < t->told[a]; j++)
    {
        float *at = p[j * s->points / t->told[a]];
        for (k = 0; k < 3; k++)
        {
            float to = t->shape[a][j][k] + (t->shape[b][j][k] - t->shape[a][j][k]) * u;
            at[k] += (to - at[k]) * w;
        }
    }
    Bounds(cloth, (const float (*)[4])p, s->points);
}

static void OnTurns(BYTE *cloth, DWORD step)
{
    if (g_on && !(U32AT(cloth, 0x1B0) & 1))
    {
        __try
        {
            Sheet *s = Known(cloth);
            if (s && s->by >= 0 && s->by != g_me && s->track >= 0)
                Led(s);
        }
        __except (EXCEPTION_EXECUTE_HANDLER)
        {
            Log("cloth fault turns");
            g_on = 0;
        }
    }
    ((TurnsFn)GAME(0xE4BE0))(cloth, step);
}

/* ------------------------------------------------------------------ the steps, the levels */

void SheetsStep(DWORD now)
{
    int i;
    g_me = WireMe();
    if (!g_on || g_me < 0)
        return;
    __try
    {
        for (i = 0; i < g_sheet_count; i++)
        {
            Sheet *s = &g_sheets[i];
            if (s->by < 0)
                continue;
            if (!Hangs(s->cloth) || (int)U32AT(s->cloth, 0x78) != s->points)
                Over(s);
            else if (s->by == g_me)
                Tell(s, now);
            else if (GetTickCount() - s->heard > SILENT)
                Unheard(s);
            else if (s->track >= 0 && g_tracks[s->track].ends)
                ((WakesFn)GAME(0xE4C70))(s->cloth, 8);
        }
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("cloth fault step");
        g_on = 0;
    }
}

void SheetsGone(int place)
{
    int i;
    for (i = 0; i < g_sheet_count; i++)
        if (g_sheets[i].by == place && place != g_me)
            Over(&g_sheets[i]);
    if (place >= 0 && place < MAX_PLAYERS)
        g_clock[place].known = 0;
}

void SheetsLevel(void)
{
    int i;
    g_sheet_count = 0;
    for (i = 0; i < TRACKS && g_tracks; i++)
        g_tracks[i].sheet = -1;
    memset(g_clock, 0, sizeof g_clock);
    g_told_at = 0;
}

int SheetsBegin(BYTE *image)
{
    static const struct { DWORD at, was; void *ours; } table[] = {{CLOTH + 0x158, 0xDF7C0, (void *)OnMeets}, {CLOTH + 0xE0, 0xE4BE0, (void *)OnTurns}};
    int i;
    if (!PlacesRight(image, Places, sizeof Places / sizeof Places[0], "cloth"))
        return 0;
    for (i = 0; i < 2; i++)
        if (PTRAT(GAME(table[i].at), 0) != GAME(table[i].was))
        {
            Log("cloth off pointer=%lX", table[i].at);
            return 0;
        }
    g_tracks = (Track *)calloc(TRACKS, sizeof *g_tracks);
    if (!g_tracks)
        return 0;
    SheetsLevel();
    for (i = 0; i < 2; i++)
    {
        BYTE *at = GAME(table[i].at);
        DWORD old;
        if (!VirtualProtect(at, 8, PAGE_READWRITE, &old))
        {
            Log("cloth off protect=%lX", table[i].at);
            return 0;
        }
        InterlockedExchangePointer((void *volatile *)at, table[i].ours);
        VirtualProtect(at, 8, old, &old);
    }
    g_on = 1;
    Log("cloth on");
    return 1;
}
