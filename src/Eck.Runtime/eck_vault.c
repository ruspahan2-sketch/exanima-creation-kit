/*
 * The shape of the tops of the rooms (eck_ceiling.c): their points, how the picture of the stone lies on them, which faces are one round one. Nothing of the game is called here.
 *
 * A cell of a level has black pieces over its walls (FUN_100145C90): a slope that begins at the edge of the cell, 70 cm behind the face of the wall, and is up 150 cm from that edge, and a flap that lies level on
 * the top of the wall. The game looks at them from above, so nobody made them meet the walls: over the face of a wall the slope is 60 cm higher than its top, and from below one looks in over every wall into a dark
 * recess; the slope of a corner that stands into the room is one triangle drawn from a point; a wall that ends in the room, a niche, a wall aslant have pieces that do not even meet their neighbours'. That was the
 * black slit over the walls, the holes and the twisted faces of the user's point 81. So the slope is not taken over: a band of stone runs along the face of the wall, 3 cm before it, its lower edge 5 cm under the
 * wall's top, 28 cm high, and the vault springs from its upper edge. It runs straight across a niche or a doorway, bends over an arch and goes round the corners. Where a wall's face is, how high it goes, where it
 * ends is taken from the stones of the piece itself, once for every model of the set; where the black is up, and what is level of it, stays as the game has it.
 */
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include "eck_vault.h"

const Kind Kinds[KINDS] = {
    {"GEWS_UWA", {"uw01wall00", "+uw01_fl00"}, 600, 300, 0, 0.5f, 500, {0.0885f, 0.188f}},
    {"GEWS_UBB01Mz", {"rock cliff a01", "trn_rocka01"}, 600, 600, 270, 2.0f, 300},
    {"GEWS_UBB", {"ub6wl01", "+ub6floorb01"}, 600, 350, 0, 0.5f, 500, {0.896f, 1.0f}},
    {"GEWS_UBM", {"+uwb01_floors5", "ubmawl00"}, 600, 600, 0, 0.5f, 500},
    {"GEWS_UWB", {"+uwb02_floor1a", "+uwb03_floor1a", "+uwb01_floora"}, 600, 600, 0, 0.5f, 500},
    {"GEWS_StnMs", {"rock cliff a01", "trn_rocka01"}, 600, 600, 270, 2.0f, 300},
    {"GEWS_USA", {"uswbw01", "uswwi01"}, 600, 312, 0, 0.5f, 500},
    {"GEWS_Goth", {"gothastonesmtha", "walllmsg01"}, 400, 400, 0, 0.5f, 500},
    {"GEWS_SWA", {"+FloorWodPl5A1", "wodpl10"}, 600, 600, 0, 0, 500},
    {"GEWS_TSA", {"+FloorWodPl5A1", "wodpl10"}, 600, 600, 0, 0, 500},
    {"", {"trn_rocka01", "+uw01_fl00"}, 600, 600, 0, 0.5f, 500},
};

int KindOf(const char *set)
{
    int i;
    for (i = 0; Kinds[i].set[0] && _strnicmp(set, Kinds[i].set, strlen(Kinds[i].set)); i++)
        ;
    return i;
}

/* the level that is reckoned now */
static const Cell *g_cells;
static const Room *g_rooms;
static const DWORD *g_room_of;
static const Wall *g_walls;
static int *g_wall_first, *g_wall_next;         /* the pieces of a cell, by its number */
static int g_count, g_across, g_down, g_wall_count;

/* what is made of a cell */
Point VaultPoints[VAULT_CORNERS];
float VaultUv[VAULT_CORNERS][2];
int VaultSmooth[VAULT_CORNERS / 3];
#define g_points VaultPoints
#define g_uv VaultUv
#define g_smooth VaultSmooth

#define MOST_CORNERS 6000
#define ON_WALL 0x40000000       /* (of a face, among those numbers: it lies on the walls) */
static Point g_from[MOST_CORNERS];

/* The black of a cell from the pieces of its walls, as the game puts it together (FUN_100145C90): theirs, turned as they are, and what they leave open of the cell, by 150 cm, level */
static int Together(const Cell *cell, Point *to, int most)
{
    static const int turn[6] = {0, 1, 2, 1, 3, 2};
    BYTE has[16] = {0};
    int i, k, q, c, n = 0;
    for (i = g_wall_first[cell->number]; i >= 0; i = g_wall_next[i])
    {
        const float *way = g_walls[i].way;
        int corners = VaultModel(g_walls[i].model, VAULT_BLACK, to + n, most - n);
        for (k = n; k + 2 < n + corners; k += 3)
        {
            float area;
            for (c = 0; c < 3; c++)
            {
                float x = to[k + c].p[0], y = to[k + c].p[1], z = to[k + c].p[2];
                for (q = 0; q < 3; q++)
                    to[k + c].p[q] = x * way[q] + y * way[3 + q] + z * way[6 + q];
            }
            {
                const float *a = to[k].p, *b = to[k + 1].p, *d = to[k + 2].p;
                area = (b[0] - a[0]) * (d[2] - a[2]) - (d[0] - a[0]) * (b[2] - a[2]);
                for (q = 0; q < 16 && fabsf(area) > 1; q++)
                {
                    float x = (q & 3) * 150.0f - 225 + 3, z = (q >> 2) * 150.0f - 225 + 7, u = ((x - a[0]) * (d[2] - a[2]) - (d[0] - a[0]) * (z - a[2])) / area, v = ((b[0] - a[0]) * (z - a[2]) - (x - a[0]) * (b[2] - a[2])) / area;
                    has[q] |= u >= 0 && v >= 0 && u + v <= 1;
                }
            }
            /* (it looks down) */
            if (area < 0)
            {
                Point p = to[k + 1];
                to[k + 1] = to[k + 2], to[k + 2] = p;
            }
        }
        n += corners;
    }
    for (q = 0; q < 16; q++)
        for (k = 0; !has[q] && n + 6 <= most && k < 6; k++, n++)
            to[n].p[0] = ((q & 3) + (turn[k] & 1)) * 150.0f - 300, to[n].p[1] = cell->flat, to[n].p[2] = ((q >> 2) + (turn[k] >> 1)) * 150.0f - 300;
    return n;
}

static int CornersOf(const Cell *cell, Point *to, int most)
{
    static const int turn[6] = {0, 1, 2, 1, 3, 2};
    int x, z, k, n = 0;
    if (cell->thing)
        return VaultBlack(cell, to, most);
    if (cell->own)
        return Together(cell, to, most);
    for (z = 0; z < 4; z++)
        for (x = 0; x < 4; x++)
            for (k = 0; k < 6; k++, n++)
            {
                int c = x + (turn[k] & 1), r = z + (turn[k] >> 1);
                /* (its sides: above, left, below, right) */
                int down = (r == 0 && (cell->ends & 1)) || (c == 0 && (cell->ends & 2)) || (r == 4 && (cell->ends & 4)) || (c == 4 && (cell->ends & 8));
                to[n].p[0] = c * 150.0f - 300, to[n].p[1] = down ? cell->low : cell->flat, to[n].p[2] = r * 150.0f - 300;
            }
    return n;
}

/* Over a wide room the top goes on rising: the farther from where it comes down to a wall or a pillar the higher, so a hall has a vault and the squares of the town below the ground lie under a dome
 * that is lost in the dark. A map of the level, so many places to a cell: at first 0 where the top comes down, then how far that is, then how much higher it is there */
static float *g_rise, *g_hill, g_low, g_flat;   /* (low - how high the black lies on the walls; flat - the tops of what lies under a hill) */
static int g_per, g_wide, g_deep;
#define FAR_AWAY 1e12f

static void Mark(const Point *t, float x0, float z0, float flat)
{
    float step = 600.0f / g_per, lox = 1e9f, loz = 1e9f, hix = -1e9f, hiz = -1e9f, area;
    int i, x, z;
    for (i = 0; i < 3; i++)
        lox = min(lox, t[i].p[0]), hix = max(hix, t[i].p[0]), loz = min(loz, t[i].p[2]), hiz = max(hiz, t[i].p[2]);
    area = (t[1].p[0] - t[0].p[0]) * (t[2].p[2] - t[0].p[2]) - (t[2].p[0] - t[0].p[0]) * (t[1].p[2] - t[0].p[2]);
    if (fabsf(area) < 1)
        return;
    for (z = max(0, (int)floorf((loz + z0) / step)); z < g_deep && (z + 0.5f) * step <= hiz + z0; z++)
        for (x = max(0, (int)floorf((lox + x0) / step)); x < g_wide && (x + 0.5f) * step <= hix + x0; x++)
        {
            float px = (x + 0.5f) * step - x0, pz = (z + 0.5f) * step - z0, w[3];
            for (i = 0; i < 3; i++)
            {
                const float *b = t[(i + 1) % 3].p, *c = t[(i + 2) % 3].p;
                w[i] = ((b[0] - px) * (c[2] - pz) - (c[0] - px) * (b[2] - pz)) / area;
            }
            if (w[0] >= -1e-4f && w[1] >= -1e-4f && w[2] >= -1e-4f && w[0] * t[0].p[1] + w[1] * t[1].p[1] + w[2] * t[2].p[1] > flat - 3)
                g_rise[z * g_wide + x] = FAR_AWAY;
        }
}

/* the squares of the ways to the nearest 0 along a line (P. Felzenszwalb, D. Huttenlocher) */
static void Line(float *f, int n, int step, float *d, int *v, float *z)
{
    int k = 0, q;
    v[0] = 0, z[0] = -1e20f, z[1] = 1e20f;
    for (q = 1; q < n; q++)
    {
        float s;
        for (;; k--)
        {
            s = ((f[q * step] + (float)q * q) - (f[v[k] * step] + (float)v[k] * v[k])) / (2.0f * (q - v[k]));
            if (s > z[k] || !k)
                break;
        }
        if (s > z[k])
            k++;
        v[k] = q, z[k] = k ? s : -1e20f, z[k + 1] = 1e20f;
    }
    for (q = 0, k = 0; q < n; q++)
    {
        while (z[k + 1] < q)
            k++;
        d[q] = (float)(q - v[k]) * (q - v[k]) + f[v[k] * step];
    }
    for (q = 0; q < n; q++)
        f[q * step] = d[q];
}

static void Even(float *f, int n, int step, int round_, float *d)
{
    float sum = 0;
    int i;
    for (i = -round_; i < n; i++)
    {
        if (i + round_ < n)
            sum += f[(i + round_) * step];
        if (i - round_ - 1 >= 0)
            sum -= f[(i - round_ - 1) * step];
        if (i >= 0)
            d[i] = sum / (2 * round_ + 1);
    }
    for (i = 0; i < n; i++)
        f[i * step] = d[i];
}

/* the same down all columns at once, row by row; rows - room for as much again */
static void EvenDown(float *f, int wide, int deep, int round_, float *rows, float *sum)
{
    int i, x;
    memset(sum, 0, wide * sizeof(float));
    for (i = -round_; i < deep; i++)
    {
        const float *in = i + round_ < deep ? f + (size_t)(i + round_) * wide : NULL, *out = i - round_ - 1 >= 0 ? f + (size_t)(i - round_ - 1) * wide : NULL;
        for (x = 0; in && x < wide; x++)
            sum[x] += in[x];
        for (x = 0; out && x < wide; x++)
            sum[x] -= out[x];
        for (x = 0; i >= 0 && x < wide; x++)
            rows[(size_t)i * wide + x] = sum[x] / (2 * round_ + 1);
    }
    memcpy(f, rows, (size_t)wide * deep * sizeof(float));
}

/* how much higher the top is over a place of the level */
static float Rise(float x, float z)
{
    float step = 600.0f / g_per, fx = (x + (g_wide / g_per / 2) * 600.0f) / step - 0.5f, fz = (z + (g_deep / g_per / 2) * 600.0f) / step - 0.5f, a, b;
    int c, r;
    if (!g_rise)
        return 0;
    fx = max(0, min(g_wide - 1.001f, fx)), fz = max(0, min(g_deep - 1.001f, fz));
    c = (int)fx, r = (int)fz;
    fx -= c, fz -= r;
    a = g_rise[r * g_wide + c] * (1 - fx) + g_rise[r * g_wide + c + 1] * fx;
    b = g_rise[(r + 1) * g_wide + c] * (1 - fx) + g_rise[(r + 1) * g_wide + c + 1] * fx;
    return a * (1 - fz) + b * fz;
}

/* Some rooms of a level under the ground lie under the open sky (eck_ceiling.c, Sky) and have no tops. From there one looks at the others over their walls, from outside, and the inner side of the far half of a vault
 * would be seen. So these have a second side, black: the same turned over, and with it the game's own black as it is. That one begins at the edge of the cell, at the top of the wall; the vault is as high there as over
 * the room where the way out is, and one would look in below it over every passage (counted with rays: camera_report.md) */
static const BYTE *g_open;
static BYTE *g_covered;                 /* of the cells: it has a top */
static Point g_over[MOST_CORNERS];      /* the black of the cell that was asked for last */
static int g_over_of, g_over_corners;

void VaultSky(const BYTE *open)
{
    int i;
    free(g_covered);
    g_open = open, g_over_of = -1;
    g_covered = (BYTE *)calloc((size_t)g_across * g_down, 1);
    for (i = 0; g_covered && i < g_count; i++)
        g_covered[g_cells[i].number] = !open[g_cells[i].room];
}

/* A place on the head of a pillar that stands beside such a room: it must not look out of the black, neither over the wall nor past the side of the cell (number - that of the pillar) */
static void Within(int number, float at[3])
{
    int column = (int)floorf(at[0] / 600) + g_across / 2, row = (int)floorf(at[2] / 600) + g_down / 2, of = number, i, k;
    float x, z, high = -1, most = -1;
    if (column >= 0 && row >= 0 && column < g_across && row < g_down && g_covered[row * g_across + column])
        of = row * g_across + column;
    x = (of % g_across - g_across / 2 + 0.5f) * 600, z = (of / g_across - g_down / 2 + 0.5f) * 600;
    at[0] = max(x - 298, min(x + 298, at[0])), at[2] = max(z - 298, min(z + 298, at[2]));
    if (g_over_of != of)
    {
        for (i = 0; i < g_count && g_cells[i].number != of; i++)
            ;
        g_over_corners = i < g_count ? CornersOf(&g_cells[i], g_over, MOST_CORNERS) : 0, g_over_of = of;
    }
    x = at[0] - x, z = at[2] - z;
    for (i = 0; i + 2 < g_over_corners; i += 3)
    {
        const float *a = g_over[i].p, *b = g_over[i + 1].p, *d = g_over[i + 2].p;
        float area = (b[0] - a[0]) * (d[2] - a[2]) - (d[0] - a[0]) * (b[2] - a[2]), u, v;
        for (k = 0; k < 3; k++)
            most = max(most, g_over[i + k].p[1]);
        if (fabsf(area) < 1)
            continue;
        u = ((x - a[0]) * (d[2] - a[2]) - (d[0] - a[0]) * (z - a[2])) / area, v = ((b[0] - a[0]) * (z - a[2]) - (x - a[0]) * (b[2] - a[2])) / area;
        if (u >= -0.001f && v >= -0.001f && u + v <= 1.001f)
            high = max(high, a[1] + (b[1] - a[1]) * u + (d[1] - a[1]) * v);
    }
    /* (where the black is as high as it goes the head reaches up to the vault as ever) */
    if (high > 0 && high < most - 3)
        at[1] = min(at[1], high);
}

/* What stands in a room and bears its top: a pillar or a column that ends lower gets a head of stone that widens up to it (as the set's own columns have). Where it stands, its two axes along the floor and
 * half its size along them, its top; round - it is a column */
typedef struct { float at[3], axis[2][2], half[2], top; int round, cell; } Pillar;
#define MOST_PILLARS 4000
static Pillar *g_pillars;
static int g_pillar_count;

/* its head: from within the top of the pillar outwards and up to the top of the room */
static int Head(const Pillar *of, const Kind *kind, float flat, const float *place, int out)
{
    int sides = of->round ? 12 : 4, i, k, c;
    float wider, low = of->top - 24, length;
    flat += min(0, Rise(of->at[0], of->at[2]));
    if (flat < of->top + 5)
        return out;
    wider = (flat - of->top) * 0.85f;
    for (i = 0; i < sides && out + 6 <= VAULT_CORNERS; i++)
    {
        float corner[2][2], point[4][3];
        for (k = 0; k < 2; k++)
        {
            float turn = of->round ? (i + k) * 6.2831853f / sides : (i + k) * 1.5707963f + 0.78539816f;
            corner[k][0] = of->round ? cosf(turn) : cosf(turn) > 0 ? 1.0f : -1.0f;
            corner[k][1] = of->round ? sinf(turn) : sinf(turn) > 0 ? 1.0f : -1.0f;
        }
        for (k = 0; k < 4; k++)
        {
            const float *to = corner[k & 1];
            float a = to[0] * (k & 2 ? of->half[0] + wider : of->half[0] * 0.8f), b = to[1] * (k & 2 ? of->half[1] + wider : of->half[1] * 0.8f);
            point[k][0] = of->at[0] + of->axis[0][0] * a + of->axis[1][0] * b;
            point[k][1] = k & 2 ? flat + 1 : low;
            point[k][2] = of->at[2] + of->axis[0][1] * a + of->axis[1][1] * b;
            if (g_open && g_covered && (k & 2))
                Within(of->cell, point[k]);
        }
        length = sqrtf((point[1][0] - point[0][0]) * (point[1][0] - point[0][0]) + (point[1][2] - point[0][2]) * (point[1][2] - point[0][2]));
        for (c = 0; c < 6; c++, out++)
        {
            static const int turn[2][6] = {{0, 2, 1, 1, 2, 3}, {0, 1, 2, 1, 3, 2}};
            /* (its outside is seen: which way round that is depends on how its axes lie) */
            k = turn[of->axis[0][0] * of->axis[1][1] - of->axis[0][1] * of->axis[1][0] < 0][c];
            g_points[out].p[0] = point[k][0] - place[0], g_points[out].p[1] = point[k][1] - place[1], g_points[out].p[2] = point[k][2] - place[2];
            g_uv[out][0] = ((point[k][0] - point[0][0]) * (point[1][0] - point[0][0]) + (point[k][2] - point[0][2]) * (point[1][2] - point[0][2])) / max(1, length) / kind->wide + i * 0.37f;
            g_uv[out][1] = -point[k][1] * 1.28f / kind->tall;
            g_smooth[out / 3] = of->round ? 2 : 2 << i;
        }
        /* (closed below: the box round some pillars is wider than they are at their tops) */
        for (c = 0; c < 3 && out + 3 <= VAULT_CORNERS; c++, out++)
        {
            const float *to = c == 0 ? of->at : point[(c == 1) == (of->axis[0][0] * of->axis[1][1] - of->axis[0][1] * of->axis[1][0] < 0)];
            g_points[out].p[0] = to[0] - place[0], g_points[out].p[1] = low - place[1], g_points[out].p[2] = to[2] - place[2];
            g_uv[out][0] = to[0] / kind->wide, g_uv[out][1] = to[2] / kind->tall;
            g_smooth[out / 3] = 0x200000;
        }
    }
    return out;
}

/* A cell that is built of things alone (a cave: rocks stand round it) has the black over it, but no walls that reach up to it. There the black goes on downwards at the edge of the cell till it is behind the
 * rocks: how high they go is told by 30 cm along each side (0 - there are none: a way through) */
#define CREST 20
#define CREST_DEEP 125.0f
static float *g_crests;                         /* [cell][side][CREST]: the sides are above, left, below, right */
static Point *g_rock;                           /* the corners of the thing that has been looked at last */
static int g_rocks_known;
#define ROCK_CORNERS 30000

static int OfThings(int cell) { return g_wall_first && g_wall_first[cell] < 0; }

static void Crests(const void *model, const float *way, const float *at, const float *size)
{
    static const void *last;
    static int corners;
    int c0 = (int)floorf((at[0] - size[0]) / 600) + g_across / 2, c1 = (int)floorf((at[0] + size[0]) / 600) + g_across / 2, r0 = (int)floorf((at[2] - size[2]) / 600) + g_down / 2, r1 = (int)floorf((at[2] + size[2]) / 600) + g_down / 2;
    int c, r, i, any = 0;
    if (!g_crests || at[1] + size[1] < 100 || at[1] - size[1] > 300 || size[0] + size[2] < 50 || c1 - c0 > 6 || r1 - r0 > 6)
        return;
    for (r = max(0, r0); r <= min(g_down - 1, r1); r++)
        for (c = max(0, c0); c <= min(g_across - 1, c1); c++)
            any |= g_room_of[r * g_across + c] && OfThings(r * g_across + c);
    if (!any)
        return;
    if (last != model || !g_rocks_known)
        corners = VaultModel(model, VAULT_ALONE, g_rock, ROCK_CORNERS), last = model, g_rocks_known = 1;
    /* (one corner of every triangle, in a big one of every other: they lie closer than a span) */
    for (i = 0; i < corners; i += corners > 6000 ? 6 : 3)
    {
        const float *p = g_rock[i].p;
        float y = p[0] * way[1] + p[1] * way[4] + p[2] * way[7] + way[10], x, z, in[2], off[4];
        float *crest;
        int cell, k;
        if (y < 100)
            continue;
        x = p[0] * way[0] + p[1] * way[3] + p[2] * way[6] + way[9], z = p[0] * way[2] + p[1] * way[5] + p[2] * way[8] + way[11];
        c = (int)floorf(x / 600) + g_across / 2, r = (int)floorf(z / 600) + g_down / 2;
        if (c < 0 || r < 0 || c >= g_across || r >= g_down || !g_room_of[cell = r * g_across + c] || !OfThings(cell))
            continue;
        in[0] = x - (c - g_across / 2) * 600.0f, in[1] = z - (r - g_down / 2) * 600.0f;
        off[0] = in[1], off[1] = in[0], off[2] = 600 - in[1], off[3] = 600 - in[0];
        for (k = 0; k < 4; k++)
            if (off[k] < CREST_DEEP)
            {
                crest = &g_crests[(cell * 4 + k) * CREST + min(CREST - 1, (int)(in[k & 1] / (600 / CREST)))];
                *crest = max(*crest, min(y, 400));
            }
    }
}

/* a thing that stands in a room, when it is as high as the room is: over it the top does not rise, and a pillar that ends lower gets a head */
void VaultBears(const char *name, const void *model, const float *middle, const float *half, const float *way)
{
    int i, k, x, z;
    float at[3], size[3], step = 600.0f / max(1, g_per);
    if (!g_rise)
        return;
    for (k = 0; k < 3; k++)
    {
        at[k] = middle[0] * way[k] + middle[1] * way[3 + k] + middle[2] * way[6 + k] + way[9 + k];
        size[k] = fabsf(half[0] * way[k]) + fabsf(half[1] * way[3 + k]) + fabsf(half[2] * way[6 + k]);
    }
    Crests(model, way, at, size);
    x = (int)floorf(at[0] / 600) + g_across / 2, z = (int)floorf(at[2] / 600) + g_down / 2;
    if (size[0] < 900 && size[2] < 900 && x >= 0 && z >= 0 && x < g_across && z < g_down && g_room_of[z * g_across + x])
    {
        const Room *room = &g_rooms[g_room_of[z * g_across + x] - 1];
        float top = at[1] + size[1];
        int column = !_strnicmp(name, "column", 6), pillar = column || !_strnicmp(name, "pillar", 6);
        if (at[1] - size[1] < 200 && size[1] > 90 && top < room->flat + 40 && top > (pillar ? 260 : room->flat - 40) && Kinds[room->kind].steep < 1)
        {
            float x0 = (g_across / 2) * 600.0f, z0 = (g_down / 2) * 600.0f;
            int lox = max(0, (int)((at[0] - size[0] + x0) / step)), hix = min(g_wide - 1, (int)((at[0] + size[0] + x0) / step));
            int loz = max(0, (int)((at[2] - size[2] + z0) / step)), hiz = min(g_deep - 1, (int)((at[2] + size[2] + z0) / step)), p, q;
            for (p = loz; p <= hiz; p++)
                for (q = lox; q <= hix; q++)
                    g_rise[p * g_wide + q] = 0;
            /* (it stands upright, is not a bar and not a tower) */
            if (pillar && top < room->flat - 25 && fabsf(way[4]) > 0.99f * sqrtf(way[3] * way[3] + way[4] * way[4] + way[5] * way[5]) && g_pillars && g_pillar_count < MOST_PILLARS)
            {
                Pillar *of = &g_pillars[g_pillar_count];
                float length;
                memcpy(of->at, at, 12);
                for (k = 0; k < 2; k++)
                {
                    const float *axis = way + 6 * k;
                    length = max(1e-3f, sqrtf(axis[0] * axis[0] + axis[2] * axis[2]));
                    of->axis[k][0] = axis[0] / length, of->axis[k][1] = axis[2] / length, of->half[k] = half[2 * k] * length;
                }
                of->top = top, of->round = column, of->cell = z * g_across + x;
                for (i = 0; i < 2 && of->half[i] > 25 && of->half[i] < 110; i++)
                    ;
                if (i == 2)
                    g_pillar_count++;
            }
        }
    }
}

int VaultPillars(void) { return g_pillar_count; }

/* How the top of a cell meets each of its four sides (above, left, below, right), by 150 cm of it, from the lower X or Z on: not at all (a wall is there), level, going up along it, going down */
enum { NO_TOP, LEVEL_TOP, UP_TOP, DOWN_TOP };
static BYTE *g_sides;                           /* [cell][4 * side + place] */
#define SIDES_OF(cell) (g_sides + (size_t)(cell)*16)

static void SideAt(int cell, const float *a, int high_a, const float *b, int high_b)
{
    int k, i;
    for (k = 0; k < 4 && (high_a || high_b); k++)
    {
        int axis = k & 1 ? 2 : 0, across = 2 - axis;
        float edge = k < 2 ? -300.0f : 300.0f;
        if (fabsf(a[across] - edge) < 2 && fabsf(b[across] - edge) < 2)
            for (i = 0; i < 4; i++)
                if (min(a[axis], b[axis]) < i * 150 - 225 && max(a[axis], b[axis]) > i * 150 - 225)
                    SIDES_OF(cell)[4 * k + i] = (BYTE)(high_a && high_b ? LEVEL_TOP : (a[axis] < b[axis]) == high_b ? UP_TOP : DOWN_TOP);
    }
}

/* the map of the level: where the tops come down */
static int Lows(void)
{
    float x0 = (g_across / 2) * 600.0f, z0 = (g_down / 2) * 600.0f;
    int i, k, q, n;
    g_per = g_across * g_down > 8192 ? 6 : 12;
    g_wide = g_across * g_per, g_deep = g_down * g_per, g_low = g_flat = 0;
    free(g_rise);
    g_rise = (float *)calloc((size_t)g_wide * g_deep, sizeof(float));
    if (!g_rise)
        return 0;
    for (i = 0; i < g_count; i++)
    {
        const float *place = g_cells[i].place;
        n = CornersOf(&g_cells[i], g_from, MOST_CORNERS);
        g_low = max(g_low, g_cells[i].low);
        if (g_rooms[g_cells[i].room].plain)
            g_flat = max(g_flat, g_rooms[g_cells[i].room].flat);
        for (k = 0; k + 2 < n; k += 3)
        {
            Mark(&g_from[k], place[0] + x0, place[2] + z0, g_cells[i].flat);
            for (q = 0; q < 3; q++)
                SideAt(g_cells[i].number, g_from[k + q].p, g_from[k + q].p[1] > g_cells[i].flat - 3, g_from[k + (q + 1) % 3].p, g_from[k + (q + 1) % 3].p[1] > g_cells[i].flat - 3);
        }
    }
    return 1;
}

/* What lies over a level under the open sky: a hill, whose surface people walk on and the sun shines on. The tops stay under it, or they stick out of it - nobody sees that from above, but the sun would shine on them
 * and a camera behind somebody up there would stop at them. The lowest of it within a metre round each place */
#define NO_HILL 1e8f
void VaultHill(const Point *corners, int count)
{
    float step = 600.0f / max(1, g_per), x0 = (g_across / 2) * 600.0f, z0 = (g_down / 2) * 600.0f, *lowest;
    int i, k, x, z, places = g_wide * g_deep;
    free(g_hill);
    g_hill = (float *)malloc((size_t)places * sizeof(float)), lowest = (float *)malloc((size_t)places * sizeof(float));
    if (!g_hill || !lowest || !g_rise)
    {
        free(g_hill), free(lowest), g_hill = NULL;
        return;
    }
    for (i = 0; i < places; i++)
        g_hill[i] = lowest[i] = NO_HILL;
    for (i = 0; i + 2 < count; i += 3)
    {
        const float *a = corners[i].p, *b = corners[i + 1].p, *c = corners[i + 2].p;
        float area = (b[0] - a[0]) * (c[2] - a[2]) - (c[0] - a[0]) * (b[2] - a[2]);
        if (fabsf(area) < 1)
            continue;
        for (z = max(0, (int)ceilf((min(a[2], min(b[2], c[2])) + z0) / step - 0.5f)); z < g_deep && (z + 0.5f) * step <= max(a[2], max(b[2], c[2])) + z0; z++)
            for (x = max(0, (int)ceilf((min(a[0], min(b[0], c[0])) + x0) / step - 0.5f)); x < g_wide && (x + 0.5f) * step <= max(a[0], max(b[0], c[0])) + x0; x++)
            {
                float px = (x + 0.5f) * step - x0 - a[0], pz = (z + 0.5f) * step - z0 - a[2], u = (px * (c[2] - a[2]) - (c[0] - a[0]) * pz) / area, v = ((b[0] - a[0]) * pz - px * (b[2] - a[2])) / area, y = a[1] + (b[1] - a[1]) * u + (c[1] - a[1]) * v;
                /* (its upper side) */
                if (u >= -1e-3f && v >= -1e-3f && u + v <= 1.001f && (lowest[z * g_wide + x] == NO_HILL || y > lowest[z * g_wide + x]))
                    lowest[z * g_wide + x] = y;
            }
    }
    for (z = 0; z < g_deep; z++)
        for (x = 0; x < g_wide; x++)
            for (k = max(0, z - 2); k <= min(g_deep - 1, z + 2); k++)
                for (i = max(0, x - 2); i <= min(g_wide - 1, x + 2); i++)
                    g_hill[z * g_wide + x] = min(g_hill[z * g_wide + x], lowest[k * g_wide + i]);
    free(lowest);
}

/* and how much higher they are elsewhere */
void VaultRise(void)
{
    float step = 600.0f / max(1, g_per), *line, *ends, *way, *rows;
    int *where, i, k, most = max(g_wide, g_deep) + 2, places = g_wide * g_deep;
    if (!g_rise)
        return;
    line = (float *)malloc(most * sizeof(float)), ends = (float *)malloc(most * sizeof(float)), where = (int *)malloc(most * sizeof(int)), way = (float *)malloc((size_t)places * sizeof(float)), rows = (float *)malloc((size_t)places * sizeof(float));
    if (!line || !ends || !where || !way || !rows)
    {
        free(g_rise), g_rise = NULL;
        free(line), free(ends), free(where), free(way), free(rows);
        return;
    }
    for (i = 0; i < g_wide; i++)
        Line(g_rise + i, g_deep, g_wide, line, where, ends);
    for (i = 0; i < g_deep; i++)
        Line(g_rise + (size_t)i * g_wide, g_wide, 1, line, where, ends);
    for (i = 0; i < places; i++)
    {
        int cell = i / g_wide / g_per * g_across + i % g_wide / g_per, room = (int)g_room_of[cell] - 1;
        const Kind *kind = &Kinds[room < 0 ? KINDS - 1 : g_rooms[room].kind];
        float t;
        way[i] = max(0, sqrtf(min(g_rise[i], 1e8f)) * step - step * 0.72f);
        t = max(0, way[i] - 120);
        g_rise[i] = room >= 0 && g_rooms[room].plain ? 0 : kind->steep * t * t / (t + kind->soon);
    }
    /* (its ridges, where two walls are equally far, are made round) */
    for (k = 0; k < 2; k++)
    {
        for (i = 0; i < g_deep; i++)
            Even(g_rise + (size_t)i * g_wide, g_wide, 1, (int)(150 / step), line);
        EvenDown(g_rise, g_wide, g_deep, (int)(150 / step), rows, line);
    }
    for (i = 0; i < places; i++)
    {
        float t = min(1, way[i] / 250);
        g_rise[i] *= t * t * (3 - 2 * t);
    }
    for (i = 0; i < places && g_hill; i++)
        if (g_hill[i] < NO_HILL)
        {
            /* (beside the rooms, too: a top that ends on the border of its cell goes halfway by what is beyond it, and along two sides of the hill they stood 60 cm out of its turf till 0.9.78) */
            int room = (int)g_room_of[i / g_wide / g_per * g_across + i % g_wide / g_per] - 1;
            float flat = room >= 0 && g_rooms[room].flat > 0 ? g_rooms[room].flat : g_flat;
            /* (at the foot of the hill the lid of the kit's, 5 cm over the walls, keeps the sun off) */
            if (flat > 0)
                g_rise[i] = min(g_rise[i], max(g_hill[i] - 8, g_low + 3) - flat);
        }
    free(line), free(ends), free(where), free(way), free(rows);
}

/* ------------------------------------------------------------------ the walls near their tops */

#define WALL_CORNERS 60000
static Point *g_stones;                         /* the corners of a model's triangles */

/* where a model has stone within a palm of its top and over it: squares of 2.5 cm, the highest of it in each */
#define SQUARES 296
#define SQUARE 2.5f
#define SQUARE_FROM -370.0f
#define NEAR_TOP 14.0f
static float *g_squares;
typedef struct { float x, z, y; } Post;
#define MOST_POSTS 40000
static Post *g_posts;
static int g_post_count;
/* how far that stone stands from the side -Z of the cell, by 30 cm of the way along it, and from the side -X */
#define SPANS 24
#define SPAN 30.0f
#define SPAN_FROM -360.0f
static float g_stands[2][SPANS], g_tops[2][SPANS];

/* a triangle of that stone: its edges by points 2.4 cm apart, and the squares it covers */
static void Strew(const float *a, const float *b, const float *c, int whole)
{
    const float *p[3];
    float area = (b[0] - a[0]) * (c[2] - a[2]) - (c[0] - a[0]) * (b[2] - a[2]);
    int i, k, n;
    p[0] = a, p[1] = b, p[2] = c;
    for (i = 0; i < 3; i++)
    {
        const float *from = p[i], *to = p[(i + 1) % 3];
        float by[3];
        int steps = min(400, (int)((fabsf(to[0] - from[0]) + fabsf(to[2] - from[2])) / 2.4f) + 1);
        for (k = 0; k < 3; k++)
            by[k] = (to[k] - from[k]) / steps;
        for (n = 0; n < steps; n++)
        {
            float at[2] = {from[0] + by[0] * n, from[2] + by[2] * n}, y = from[1] + by[1] * n;
            int x, z;
            /* (where two pieces meet stands the side of the thicker one) */
            for (k = 0; k < 2; k++)
                if (at[1 - k] < -150 && at[k] > SPAN_FROM && at[k] < -SPAN_FROM && fabsf(fabsf(at[k]) - 150) > 2 && fabsf(fabsf(at[k]) - 300) > 2)
                    x = (int)((at[k] - SPAN_FROM) / SPAN), g_stands[k][x] = max(g_stands[k][x], at[1 - k] + 300), g_tops[k][x] = max(g_tops[k][x], y);
            if (!whole)
                continue;
            x = (int)((at[0] - SQUARE_FROM) / SQUARE), z = (int)((at[1] - SQUARE_FROM) / SQUARE);
            if (x >= 0 && z >= 0 && x < SQUARES && z < SQUARES && g_squares[z * SQUARES + x] < y)
                g_squares[z * SQUARES + x] = y;
        }
    }
    if (whole && fabsf(area) > 12)
    {
        float by_x = ((b[1] - a[1]) * (c[2] - a[2]) - (c[1] - a[1]) * (b[2] - a[2])) / area, by_z = ((b[0] - a[0]) * (c[1] - a[1]) - (c[0] - a[0]) * (b[1] - a[1])) / area;
        int row = max(0, (int)ceilf((min(a[2], min(b[2], c[2])) - SQUARE_FROM) / SQUARE - 0.5f)), last = min(SQUARES - 1, (int)floorf((max(a[2], max(b[2], c[2])) - SQUARE_FROM) / SQUARE - 0.5f));
        for (; row <= last; row++)
        {
            float z = SQUARE_FROM + (row + 0.5f) * SQUARE, lo = 1e9f, hi = -1e9f;
            int x, end;
            for (i = 0; i < 3; i++)
            {
                const float *from = p[i], *to = p[(i + 1) % 3];
                if ((from[2] > z) != (to[2] > z))
                {
                    float at = from[0] + (to[0] - from[0]) * (z - from[2]) / (to[2] - from[2]);
                    lo = min(lo, at), hi = max(hi, at);
                }
            }
            x = max(0, (int)ceilf((lo - SQUARE_FROM) / SQUARE - 0.5f)), end = min(SQUARES - 1, (int)floorf((hi - SQUARE_FROM) / SQUARE - 0.5f));
            for (; lo <= hi && x <= end; x++)
            {
                float y = a[1] + by_x * (SQUARE_FROM + (x + 0.5f) * SQUARE - a[0]) + by_z * (z - a[2]);
                if (g_squares[row * SQUARES + x] < y)
                    g_squares[row * SQUARES + x] = y;
            }
        }
    }
}

static void Posts(const void *model, float over, int whole)
{
    int n = VaultModel(model, VAULT_STONES, g_stones, WALL_CORNERS), i, k;
    for (i = 0; i < SQUARES * SQUARES && whole; i++)
        g_squares[i] = -1e9f;
    for (i = 0; i < SPANS; i++)
        g_stands[0][i] = g_stands[1][i] = -1, g_tops[0][i] = g_tops[1][i] = 0;
    g_post_count = 0;
    for (i = 0; i + 2 < n; i += 3)
    {
        float left[4][3];
        int many = 0;
        if (max(g_stones[i].p[1], max(g_stones[i + 1].p[1], g_stones[i + 2].p[1])) < over)
            continue;
        /* (what is under that line is cut off) */
        for (k = 0; k < 3; k++)
        {
            const float *p = g_stones[i + k].p, *q = g_stones[i + (k + 1) % 3].p;
            float t = p[1] == q[1] ? 0 : (over - p[1]) / (q[1] - p[1]);
            if (p[1] >= over)
                memcpy(left[many++], p, 12);
            if ((p[1] >= over) != (q[1] >= over))
                left[many][0] = p[0] + (q[0] - p[0]) * t, left[many][1] = over, left[many][2] = p[2] + (q[2] - p[2]) * t, many++;
        }
        for (k = 1; k + 1 < many; k++)
            Strew(left[0], left[k], left[k + 1], whole);
    }
    for (i = 0; i < SQUARES * SQUARES && whole && g_post_count < MOST_POSTS; i++)
        if (g_squares[i] > 0)
        {
            g_posts[g_post_count].x = SQUARE_FROM + (i % SQUARES + 0.5f) * SQUARE;
            g_posts[g_post_count].z = SQUARE_FROM + (i / SQUARES + 0.5f) * SQUARE;
            g_posts[g_post_count++].y = g_squares[i];
        }
}

/* how high the stone goes about a place, a hand's breadth round it; 0 - there is none */
static float Highest(float x, float z, float round_, float deep)
{
    int x0 = max(0, (int)ceilf((x - round_ - SQUARE_FROM) / SQUARE - 0.5f)), x1 = min(SQUARES - 1, (int)floorf((x + round_ - SQUARE_FROM) / SQUARE - 0.5f)), i;
    int z0 = max(0, (int)ceilf((z - deep - SQUARE_FROM) / SQUARE - 0.5f)), z1 = min(SQUARES - 1, (int)floorf((z + deep - SQUARE_FROM) / SQUARE - 0.5f));
    float best = 0;
    for (; z0 <= z1 && g_post_count; z0++)
        for (i = x0; i <= x1; i++)
            best = max(best, g_squares[z0 * SQUARES + i]);
    return best;
}

/* What the black of a piece is made of. Its corners (those in one place are one); its edges; its triangles are of three sorts: level ones over the middle of the room, some that rise to it - from the edge of
 * the cell, 70 cm behind the face of the wall, and that is why one looks in over every wall -, and a flap that lies on the wall. The line where it begins to rise, the line where it is up, the front of the
 * flap (which has the shape of the wall: it goes round corners, bends over arches) are what the new top of the piece is made from */
#define MOST_ENDS 500
#define MOST_EDGES 1500
enum { NO_LINE, FOOT_LINE, HIGH_LINE, FLAP_LINE, GUIDE_LINE };
typedef struct { int a, b, flap, rising, level, line, back; float side[2], out; short far_[48]; int hit; } Edge;
static float g_ends[MOST_ENDS][3];
static BYTE g_sheet[MOST_ENDS];                 /* of an end: which of the sheets that rise it is of, from 1 */
static Edge *g_edges;
static int g_end_count, g_edge_count, g_sheets;

static int End(const float *p)
{
    int i;
    for (i = 0; i < g_end_count; i++)
        if (fabsf(g_ends[i][0] - p[0]) + fabsf(g_ends[i][1] - p[1]) + fabsf(g_ends[i][2] - p[2]) < 2.2f)
            return i;
    if (i == MOST_ENDS)
        return MOST_ENDS - 1;
    memcpy(g_ends[i], p, 12);
    g_sheet[i] = 0;
    return g_end_count++;
}

static Edge *EdgeOf(int a, int b)
{
    int i;
    if (a > b)
        i = a, a = b, b = i;
    for (i = 0; i < g_edge_count; i++)
        if (g_edges[i].a == a && g_edges[i].b == b)
            return &g_edges[i];
    if (i == MOST_EDGES)
        return &g_edges[MOST_EDGES - 1];
    memset(&g_edges[i], 0, sizeof(Edge));
    g_edges[i].a = a, g_edges[i].b = b;
    return &g_edges[g_edge_count++];
}

static float Long(const Edge *e) { return hypotf(g_ends[e->a][0] - g_ends[e->b][0], g_ends[e->a][2] - g_ends[e->b][2]); }

/* it lies on a side of the cell and looks out of it */
static int Back(const Edge *e)
{
    const float *a = g_ends[e->a], *b = g_ends[e->b];
    int k;
    for (k = 0; k < 3; k += 2)
        if (fabsf(a[k]) > 297 && fabsf(a[k] - b[k]) < 3 && e->side[k >> 1] * a[k] > 0)
            return 1;
    return 0;
}

/* gives how high the flap lies on the walls (over an arch it is higher) */
static float Parts(const Point *black, int corners)
{
    float flat = 0, low = 1e9f;
    int i, k, q;
    g_end_count = g_edge_count = g_sheets = 0;
    for (i = 0; i < corners; i++)
        flat = max(flat, black[i].p[1]);
    flat -= 4;
    for (i = 0; i + 2 < corners; i += 3)
    {
        int at[3], high = 0, sheet = 0;
        const float *a = black[i].p, *b = black[i + 1].p, *c = black[i + 2].p;
        if (fabsf((b[0] - a[0]) * (c[2] - a[2]) - (c[0] - a[0]) * (b[2] - a[2])) < 2)
            continue;           /* (it stands upright) */
        for (k = 0; k < 3; k++)
            at[k] = End(black[i + k].p), high += black[i + k].p[1] >= flat;
        if (at[0] == at[1] || at[1] == at[2] || at[0] == at[2])
            continue;
        if (high && high < 3)
        {
            for (k = 0; k < 3; k++)
                sheet = max(sheet, g_sheet[at[k]]);
            if (!sheet)
                sheet = ++g_sheets;
            for (k = 0; k < 3; k++)
            {
                int other = g_sheet[at[k]];
                for (q = 0; other && other != sheet && q < g_end_count; q++)
                    if (g_sheet[q] == other)
                        g_sheet[q] = (BYTE)sheet;
                g_sheet[at[k]] = (BYTE)sheet;
            }
        }
        for (k = 0; k < 3; k++)
        {
            Edge *e = EdgeOf(at[k], at[(k + 1) % 3]);
            const float *from = g_ends[e->a], *to = g_ends[e->b], *third = g_ends[at[(k + 2) % 3]];
            float x = to[0] - from[0], z = to[2] - from[2], length = max(1e-3f, sqrtf(x * x + z * z)), turn = (third[0] - from[0]) * -z + (third[2] - from[2]) * x >= 0 ? 1.0f : -1.0f;
            if (high == 3)
                e->level++;
            else if (!high)
                e->flap++, e->side[0] = z / length * turn, e->side[1] = -x / length * turn;     /* (away from the flap: into the room) */
            else
                e->rising++;
        }
    }
    for (i = 0; i < g_edge_count; i++)
    {
        Edge *e = &g_edges[i];
        int lows = (g_ends[e->a][1] < flat) + (g_ends[e->b][1] < flat);
        if (e->rising == 1 && lows == 2 && Long(e) > 1)
            e->line = FOOT_LINE;
        else if (e->rising == 1 && lows == 0)
            e->line = HIGH_LINE;
    }
    for (i = 0; i < g_edge_count; i++)
    {
        Edge *e = &g_edges[i];
        if (e->flap != 1 || e->rising || e->level || Long(e) < 1)
            continue;
        /* (the ends of a flap run back to where the black rises; its back is not its front) */
        if (!g_sheet[e->a] && !g_sheet[e->b] && !Back(e))
            e->line = FLAP_LINE;
    }
    for (i = 0; i < g_edge_count; i++)
    {
        const Edge *e = &g_edges[i];
        if ((e->line == FOOT_LINE || e->line == FLAP_LINE) && fabsf(g_ends[e->a][1] - g_ends[e->b][1]) < 3 && Long(e) > 20)
            low = min(low, max(g_ends[e->a][1], g_ends[e->b][1]));
    }
    if (low > 1e8f)
        for (i = 0; i < corners; i++)
            low = min(low, black[i].p[1]);
    return low;
}

/* the edges of one of these lines, one after another: their ends, and by which edge each goes on; how many ends. used - edges that have been taken; sheet - 0, or of which sheet. (The black of a garden's arch is
 * put together of scraps that miss one another by a finger's breadth: the line goes on across that) */
#define MOST_STOPS 80
#define A_GAP 9.0f
static int Next(int line, int sheet, const BYTE *used, int at, int but, int *end)
{
    int k, q, best = -1;
    float near_ = A_GAP;
    for (k = 0; k < g_edge_count; k++)
        if (g_edges[k].line == line && !used[k] && k != but && (!sheet || g_sheet[g_edges[k].a] == sheet))
            for (q = 0; q < 2; q++)
            {
                int e = q ? g_edges[k].b : g_edges[k].a;
                float d = e == at ? -1 : line == HIGH_LINE || fabsf(g_ends[e][1] - g_ends[at][1]) > 1.5f * A_GAP ? 1e9f : hypotf(g_ends[e][0] - g_ends[at][0], g_ends[e][2] - g_ends[at][2]);
                /* (a short edge does not go on at its own other end) */
                if (d < near_ && (e == at || but < 0 || (e != g_edges[but].a && e != g_edges[but].b)))
                    near_ = d, best = k, *end = e;
            }
    return best;
}

static int Follow(int line, int sheet, BYTE *used, int *ends, int *by)
{
    int i, n, from = -1, edge = -1, end = 0;
#define MINE(k) (g_edges[k].line == line && !used[k] && (!sheet || g_sheet[g_edges[k].a] == sheet))
    for (i = 0; i < g_edge_count && from < 0; i++)
        if (MINE(i))
        {
            int left = Next(line, sheet, used, g_edges[i].a, i, &end) >= 0, right = Next(line, sheet, used, g_edges[i].b, i, &end) >= 0;
            if (!left || !right)
                from = left ? g_edges[i].b : g_edges[i].a, edge = i;
        }
    /* (one that goes round: anywhere) */
    for (i = 0; i < g_edge_count && from < 0; i++)
        if (MINE(i))
            from = g_edges[i].a, edge = i;
    if (from < 0)
        return 0;
    for (n = 0; edge >= 0 && n < MOST_STOPS - 2; n++)
    {
        ends[n] = from, by[n] = edge;
        used[edge] = 1;
        from = g_edges[edge].a == from ? g_edges[edge].b : g_edges[edge].a;
        edge = Next(line, sheet, used, from, -1, &end);
        if (edge >= 0 && end != from)
            n++, ends[n] = from, by[n] = edge, from = end;
    }
    ends[n] = from;
    return n + 1;
#undef MINE
}

/* ------------------------------------------------------------------ the top of a piece */

/* A band of stone over the wall, and the vault that springs from it. Its front at a place, in the axes of the piece (the cell's middle is 0, the wall the side -Z): x, z, its lower edge; where its lower side
 * ends. High - where the vault is up: how far from there it stays level is the business of the cell */
typedef struct { float x, z, y, back_x, back_z; } Stop;
#define MOST_LINES 6
#define MOST_HIGH 80
typedef struct
{
    const void *model;
    short lines, first[MOST_LINES], count[MOST_LINES], high_first[MOST_LINES], high_count[MOST_LINES], stops, highs;
    BYTE corner;                                /* 1 - it fills a corner of the cell: what is level there goes */
    BYTE said;
    float moved[2];                             /* its black lies so far beside the piece */
    Stop at[MOST_STOPS];
    float high[MOST_HIGH][2];
} Band;
#define MOST_BANDS 700
static Band *g_bands;
static int g_band_count, g_band_lines, g_band_none;

#define STANDS_OUT 3.0f
#define UNDER_TOP 5.0f
#define THICK 16.0f
#define TALL 28.0f
#define VAULT_AT 150.0f                         /* so far from the edge of the cell the black is up */
/* of each kind of walls: how far from the edge of the cell the front of its bands is, how high their lower edge. A crypt has walls of two thicknesses: 0 - this one has not */
static float g_front[KINDS], g_thick[KINDS], g_foot[KINDS];
/* which of the two: by how far the flap of the black reaches */
static float FrontOf(int kind, float flap) { return g_thick[kind] > 0 && flap > (g_front[kind] + g_thick[kind]) / 2 ? g_thick[kind] : g_front[kind]; }

static Point g_black[MOST_CORNERS];
static int BlackOf(const void *model) { return VaultModel(model, 1, g_black, MOST_CORNERS); }

/* how far the stones of a straight wall stand from the edge of the cell where it meets its neighbours */
static float Jambs(void)
{
    /* (a pillar may stand at one end of it) */
    float left = max(g_stands[0][7], g_stands[0][8]), right = max(g_stands[0][15], g_stands[0][16]);
    return left < 0 ? right : right < 0 ? left : min(left, right);
}

/* the walls of one kind are as thick everywhere (some have carvings that stand out farther): the front of most of them, by how often each is built */
static void Fronts(void)
{
    static short seen[KINDS][200], lows[KINDS][600];
    static const void *known[MOST_BANDS];
    static float face[MOST_BANDS], low[MOST_BANDS];
    int n = 0, i, k;
    memset(seen, 0, sizeof seen);
    memset(lows, 0, sizeof lows);
    for (i = 0; i < g_wall_count; i++)
    {
        const Wall *w = &g_walls[i];
        if (_strnicmp(w->name, "+WC", 3))
            continue;
        for (k = 0; k < n && known[k] != w->model; k++)
            ;
        if (k == n)
        {
            int corners;
            if (n == MOST_BANDS)
                continue;
            corners = BlackOf(w->model);
            known[n] = w->model, face[n] = low[n] = 0;
            if (corners)
                low[n] = Parts(g_black, corners), Posts(w->model, low[n] - NEAR_TOP, 0), face[n] = Jambs();
            n++;
        }
        if (face[k] > 5 && face[k] < 150 && low[k] > 100 && low[k] < 595)
            seen[w->kind][(int)(face[k] + 0.5f)]++, lows[w->kind][(int)low[k]]++;
    }
    for (k = 0; k < KINDS; k++)
    {
        int best = 0, at = 0;
        for (i = 0; i < 200; i++)
            if (seen[k][i] > best)
                best = seen[k][i], at = i;
        /* (two sets of one kind meet in a level, a finger's breadth apart: the thicker one's) */
        for (i = at + 1; i <= at + 6 && i < 200; i++)
            if (seen[k][i] * 6 > best)
                at = i;
        g_front[k] = at ? at + STANDS_OUT : 0;
        g_thick[k] = 0;
        for (i = 1; i < 200 && at; i++)
            if (abs(i - at) > 40 && seen[k][i] * 3 > best)
                g_thick[k] = i + STANDS_OUT;
        if (g_thick[k] > 0 && g_thick[k] < g_front[k])
        {
            float other = g_front[k];
            g_front[k] = g_thick[k], g_thick[k] = other;
        }
        for (i = best = at = 0; i < 600; i++)
            if (lows[k][i] > best)
                best = lows[k][i], at = i;
        for (i = max(0, at - 4); i < at; i++)
            if (lows[k][i] * 6 > best)
                break;
        g_foot[k] = at ? min(i, at) - UNDER_TOP : 0;
    }
}

/* as far out and as low as those of its kind when it is nearly so, or not so far */
static float Evenly(float front, int kind, float flap)
{
    float even = FrontOf(kind, flap);
    return even > 0 && front > even - 45 && front <= even + 6 ? even : front;
}
static float Foot(float rim, float top, int kind)
{
    float y = (top > 0 ? min(rim, top) : rim) - UNDER_TOP;
    return g_foot[kind] > 0 && fabsf(y - g_foot[kind]) <= 5 ? min(y, g_foot[kind]) : y;
}

static Stop *Place(Band *band, float x, float z, float y, float back_x, float back_z)
{
    Stop *s = &band->at[band->stops];
    if (band->stops == MOST_STOPS)
        return NULL;
    band->stops++, band->count[band->lines - 1]++;
    s->x = x, s->z = z, s->y = y, s->back_x = back_x, s->back_z = back_z;
    return s;
}

static int NewLine(Band *band)
{
    int k = band->lines;
    if (k == MOST_LINES)
        return 0;
    band->first[k] = band->stops, band->high_first[k] = band->highs;
    band->count[k] = band->high_count[k] = 0;
    band->lines++;
    return 1;
}

static void High(Band *band, float x, float z)
{
    if (band->highs == MOST_HIGH)
        return;
    band->high[band->highs][0] = x, band->high[band->highs][1] = z;
    band->highs++, band->high_count[band->lines - 1]++;
}

/* The vault never goes up behind the band or steeply over it (a crypt has walls so thick that the black is up at their very face): how far from the edge of the cell it is up, by how far out the band stands there */
static float UpAt(float front) { return max(VAULT_AT, front + 65); }

/* where the black of a sheet is up, from the end that lies nearer to the band's first place to the other */
static void Highs(Band *band, int sheet)
{
    BYTE used[MOST_EDGES] = {0};
    int ends[MOST_STOPS], by[MOST_STOPS], n = Follow(HIGH_LINE, sheet, used, ends, by), i, line = band->lines - 1;
    const Stop *first = &band->at[band->first[line]], *last = first + band->count[line] - 1;
    if (n < 2)
    {
        /* (an inner corner: all of it goes up to one point) */
        for (i = 0; i < g_end_count; i++)
            if (g_sheet[i] == sheet && g_ends[i][1] > first->y + UNDER_TOP + 60 && !band->high_count[line])
                High(band, g_ends[i][0], g_ends[i][2]);
        return;
    }
    {
        const float *a = g_ends[ends[0]], *b = g_ends[ends[n - 1]];
        int back = hypotf(a[0] - first->x, a[2] - first->z) + hypotf(b[0] - last->x, b[2] - last->z) > hypotf(b[0] - first->x, b[2] - first->z) + hypotf(a[0] - last->x, a[2] - last->z);
        for (i = 0; i < n; i++)
        {
            const float *v = g_ends[ends[back ? n - 1 - i : i]];
            High(band, v[0], v[2]);
        }
    }
}

static void Fewer(Band *band);

/* A straight wall, a doorway, an arch, a niche, the wall beside a corner: the band goes along the side of the cell, whatever is behind it, as far from its edge as in the pieces beside it. Where the wall itself
 * bends out into the room or a pillar stands before it, it goes round. From - to: where along that side the piece lies; across - the side is -X, not -Z */
static void Along(Band *band, int kind, float low, float from, float to, int across)
{
    enum { PARTS = 10 };
    float out[PARTS], step, most = -1, front, back = -300, at[MOST_STOPS][2], rims[2] = {1e9f, 1e9f}, flaps[2] = {0, 0}, fronts[2];
    BYTE used[MOST_EDGES] = {0};
    int ends[MOST_STOPS], by[MOST_STOPS], i, k, n = 0, arch = 0, line, parts = (int)((to - from) / 30 + 0.5f);
    step = (to - from) / parts;
#define ON_SIDE(v) (across ? (v)[2] : (v)[0])
#define FROM_EDGE(v) (across ? (v)[0] : (v)[2])
    for (k = 0; k < PARTS; k++)
        out[k] = -1;
    for (k = 0; k < parts; k++)
        out[k] = g_stands[across][(int)((from + (k + 0.5f) * step - SPAN_FROM) / SPAN)], most = max(most, out[k]);
    /* over an arch: the front of the flap has its shape */
    for (i = 0; i < g_edge_count; i++)
        if ((g_edges[i].line == FLAP_LINE || g_edges[i].line == FOOT_LINE) && max(g_ends[g_edges[i].a][1], g_ends[g_edges[i].b][1]) > low + 8)
            arch |= 1 << (g_edges[i].line == FLAP_LINE);
        else if (g_edges[i].line == FOOT_LINE)
            back = min(back, min(FROM_EDGE(g_ends[g_edges[i].a]), FROM_EDGE(g_ends[g_edges[i].b])));
    for (i = 0; i < g_edge_count; i++)
        for (k = 0; k < 2 && (g_edges[i].line == FLAP_LINE || g_edges[i].line == FOOT_LINE); k++)
        {
            const float *v = g_ends[k ? g_edges[i].b : g_edges[i].a];
            if (fabsf(ON_SIDE(v) - from) < 3)
                rims[0] = min(rims[0], v[1]);
            if (fabsf(ON_SIDE(v) - to) < 3)
                rims[1] = min(rims[1], v[1]);
        }
    for (i = 0; i < g_edge_count; i++)
        for (k = 0; k < 2 && g_edges[i].flap; k++)
        {
            const float *v = g_ends[k ? g_edges[i].b : g_edges[i].a];
            if (fabsf(ON_SIDE(v) - from) < 3)
                flaps[0] = max(flaps[0], FROM_EDGE(v) + 300);
            if (fabsf(ON_SIDE(v) - to) < 3)
                flaps[1] = max(flaps[1], FROM_EDGE(v) + 300);
        }
    for (k = 0; k < 2; k++)
        fronts[k] = g_front[kind] > 0 ? FrontOf(kind, flaps[k]) : most > 0 ? most + STANDS_OUT : 78;
    front = min(fronts[0], fronts[1]);
    if (arch)
    {
        for (k = Follow(arch & 2 ? FLAP_LINE : FOOT_LINE, 0, used, ends, by), i = 0; i < k; i++)
            if (ON_SIDE(g_ends[ends[i]]) > from + 1 && ON_SIDE(g_ends[ends[i]]) < to - 1)
            {
                float x = ON_SIDE(g_ends[ends[i]]), y = g_ends[ends[i]][1];
                int q = n;
                for (; q > 0 && at[q - 1][0] > x; q--)
                    at[q][0] = at[q - 1][0], at[q][1] = at[q - 1][1];
                at[q][0] = x, at[q][1] = y, n++;
            }
    }
    else if (most + STANDS_OUT > front + 3)
        for (k = 1; k < parts; k++)
            at[n][0] = from + k * step, at[n++][1] = low;
    if (!NewLine(band))
        return;
    for (i = -1; i <= n; i++)
    {
        float x = i < 0 ? from : i < n ? at[i][0] : to, rim = i < 0 ? rims[0] : i < n ? at[i][1] : rims[1], z = i < 0 ? fronts[0] : i < n ? front : fronts[1], inside = i < 0 ? x + 9 : i < n ? x : x - 9, y;
        if (rim > 1e8f)
            rim = low;
        if (!arch && i >= 0 && i < n)
            k = (int)((x - from) / step + 0.5f), z = max(front, max(out[k - 1], out[k]) + STANDS_OUT);
        if (arch && i >= 0 && i < n && rim > low + 8)
        {
            /* (some arches lie the farther back the higher they are) */
            float far_ = -1;
            int q;
            for (q = 0; q < g_post_count; q++)
                if (fabsf((across ? g_posts[q].z : g_posts[q].x) - x) < 8 && g_posts[q].y > rim - NEAR_TOP)
                    far_ = max(far_, (across ? g_posts[q].x : g_posts[q].z) + 300 + SQUARE / 2);
            if (far_ > 20)
                z = min(front, far_ + STANDS_OUT);
            if (z > front - 5)
                z = front;
        }
        y = Foot(rim, !g_post_count ? g_tops[across][(int)((inside - SPAN_FROM) / SPAN)] : across ? Highest(z - 316, inside, 16, 8) : Highest(inside, z - 316, 8, 16), kind);
        /* (a place that lies straight between the two beside it says nothing) */
        if (!arch && i > 0 && band->count[band->lines - 1] > 1)
        {
            Stop *s = &band->at[band->stops - 1];
            float x0 = across ? s[-1].z : s[-1].x, x1 = across ? s->z : s->x, z0 = (across ? s[-1].x : s[-1].z) + 300, z1 = (across ? s->x : s->z) + 300;
            if (fabsf(z0 + (z - z0) * (x1 - x0) / (x - x0) - z1) < 1 && fabsf(s[-1].y - s->y) < 1)
                band->stops--, band->count[band->lines - 1]--;
        }
        if (across)
            Place(band, z - 300, x, y, back, x);
        else
            Place(band, x, z - 300, y, x, back);
    }
    if (arch)
        Fewer(band);
    line = band->lines - 1;
    if (!(g_thick[kind] > 0))
        Highs(band, 1);
    else
        for (i = 0; i < band->count[line]; i++)
        {
            const Stop *s = &band->at[band->first[line] + i];
            High(band, across ? UpAt(s->x + 300) - 300 : s->x, across ? s->z : UpAt(s->z + 300) - 300);
        }
    if (!band->high_count[line])
        for (k = 0; k < 2; k++)
            if (across)
                High(band, VAULT_AT - 300, k ? to : from);
            else
                High(band, k ? to : from, VAULT_AT - 300);
}

/* a wall that ends in the room: along its face, round its end and back to the edge of the cell. left - it comes from the side -X. (Most of them have a pillar at their end that stands out farther) */
static void Stub(Band *band, int kind, int left)
{
    float side = left ? 1.0f : -1.0f, end = -1e9f, face = -1, near_ = -1, foot, front, top;
    int i, step = 0;
    for (i = 0; i < g_post_count; i++)
        if (fabsf(g_posts[i].x) <= 152 && g_posts[i].z < -150)
            end = max(end, g_posts[i].x * side + SQUARE / 2);
    for (i = 0; i < 10; i++)
        face = max(face, g_stands[0][left ? 7 + i : 16 - i]);
    if (face < 5 || !NewLine(band))
        return;
    front = Evenly(face + STANDS_OUT, kind, face - 13);
    end = min(-20, end + STANDS_OUT);
    /* (how high it goes near its corner) */
    top = Highest((end - 14) * side, front - 314, 10, 10);
    foot = Foot(g_foot[kind] > 0 ? g_foot[kind] + UNDER_TOP : 264, top, kind);
    /* (as far out as the wall beside it, as far as it goes so) */
    near_ = FrontOf(kind, face - 13);
    if (near_ > 5 && front > near_ + 3)
        for (step = 0; step < 6 && g_stands[0][left ? 7 + step : 16 - step] + STANDS_OUT <= near_ + 1; step++)
            ;
    if (step > 0 && step * SPAN - 150 < end - 10)
    {
        Place(band, -150 * side, near_ - 300, foot, -150 * side, near_ - 300 - THICK);
        Place(band, (step * SPAN - 150) * side, near_ - 300, foot, (step * SPAN - 150) * side, near_ - 300 - THICK);
        Place(band, (step * SPAN - 150) * side, front - 300, foot, (step * SPAN - 150) * side, near_ - 300 - THICK);
    }
    else
        Place(band, -150 * side, front - 300, foot, -150 * side, front - 300 - THICK);
    Place(band, end * side, front - 300, foot, (end - THICK) * side, front - 300 - THICK);
    Place(band, end * side, -300, foot, (end - THICK) * side, -300);
    High(band, -150 * side, VAULT_AT - 300), High(band, 0, VAULT_AT - 300), High(band, 0, -300);
}

/* where the vault is up over a corner of the cell, by how far out its band stands at its two ends: one lies on a side X = ... of the cell or of the corner's square, the other on a side Z = ...; whole - always, not
 * only when the walls are thick */
static int Legs(Band *band, int kind, int whole)
{
    const Stop *first = &band->at[band->first[band->lines - 1]], *last = first + band->count[band->lines - 1] - 1;
    float sx = first->x + last->x > 0 ? 1.0f : -1.0f, sz = first->z + last->z > 0 ? 1.0f : -1.0f, away[2], x, z;
    /* (how far each of the two is from standing on a side of the cell) */
    int along = whole ? fabsf(first->x) > fabsf(last->x) : fabsf(fabsf(first->x) - 150) + fabsf(fabsf(last->z) - 150) < fabsf(fabsf(first->z) - 150) + fabsf(fabsf(last->x) - 150);
    const Stop *on_x = along ? first : last, *on_z = along ? last : first;
    away[0] = away[1] = VAULT_AT;
    if (g_thick[kind] > 0)
        away[0] = UpAt(300 - fabsf(on_z->x)), away[1] = UpAt(300 - fabsf(on_x->z));
    if (!whole && away[0] == VAULT_AT && away[1] == VAULT_AT)
        return 0;
    x = sx * (300 - away[0]), z = sz * (300 - away[1]);
    if (along)
        High(band, on_x->x, z), High(band, x, z), High(band, x, on_z->z);
    else
        High(band, x, on_z->z), High(band, x, z), High(band, on_x->x, z);
    return 1;
}

/* the scraps at the top of an arch lead the line to and fro, and beside its end a wall aslant goes on into the next cell: a place it turns back at is left out there */
static void Forth(Band *band)
{
    int line = band->lines - 1, i, k;
    float low = 1e9f;
    Stop *at = &band->at[band->first[line]];
    for (i = 0; i < band->count[line]; i++)
        low = min(low, at[i].y);
    for (i = 1; i + 1 < band->count[line]; i++)
    {
        const Stop *a = &at[i - 1], *b = &at[i], *c = &at[i + 1];
        float to[3] = {b->x - a->x, b->y - a->y, b->z - a->z}, on[3] = {c->x - b->x, c->y - b->y, c->z - b->z};
        if (b->y < low + 10 && fabsf(b->x) < 303 && fabsf(b->z) < 303)
            continue;
        if (to[0] * on[0] + to[1] * on[1] + to[2] * on[2] > -0.3f * sqrtf((to[0] * to[0] + to[1] * to[1] + to[2] * to[2]) * (on[0] * on[0] + on[1] * on[1] + on[2] * on[2])) - 0.01f)
            continue;
        for (k = i; k + 1 < band->count[line]; k++)
            at[k] = at[k + 1];
        band->count[line]--, band->stops--;
        i = max(0, i - 2);
    }
}

/* the places of a line between two of them that lie farther than 1.5 cm from the straight way stay; the arches of the game have one every 15 cm */
static void Bends(const Stop *at, int from, int to, BYTE *stays)
{
    float way[3] = {at[to].x - at[from].x, at[to].y - at[from].y, at[to].z - at[from].z}, square = max(1e-3f, way[0] * way[0] + way[1] * way[1] + way[2] * way[2]), most = 1.5f * 1.5f;
    int i, best = -1;
    for (i = from + 1; i < to; i++)
    {
        float off[3] = {at[i].x - at[from].x, at[i].y - at[from].y, at[i].z - at[from].z}, t = max(0, min(1, (off[0] * way[0] + off[1] * way[1] + off[2] * way[2]) / square)), d;
        off[0] -= way[0] * t, off[1] -= way[1] * t, off[2] -= way[2] * t;
        d = off[0] * off[0] + off[1] * off[1] + off[2] * off[2];
        if (d > most)
            most = d, best = i;
    }
    if (best < 0)
        return;
    stays[best] = 1;
    Bends(at, from, best, stays), Bends(at, best, to, stays);
}

static void Fewer(Band *band)
{
    BYTE stays[MOST_STOPS] = {0};
    int line = band->lines - 1, n = band->count[line], i, k = 0;
    Stop *at = &band->at[band->first[line]];
    if (n < 4)
        return;
    stays[0] = stays[n - 1] = 1;
    Bends(at, 0, n - 1, stays);
    for (i = 0; i < n; i++)
        if (stays[i])
            at[k++] = at[i];
    band->count[line] = (short)k, band->stops -= (short)(n - k);
}

/* corners, walls aslant, arches over a whole cell: beside the front of the flap (or, without one, where the black begins to rise), as far out from each of its edges as the stones nearest to it stand */
static void Beside(Band *band, int kind, int corner, int inner, float low)
{
#define MOST_GUIDES 300
    static struct { float x, z, y, rise, length, way[2], side[2]; int of; } guides[MOST_GUIDES];
    static BYTE used[MOST_EDGES];
    int ends[MOST_STOPS], by[MOST_STOPS], i, k, n;
    const int guide = GUIDE_LINE;
    for (i = 0; i < g_edge_count; i++)
    {
        Edge *e = &g_edges[i];
        if (e->line != FOOT_LINE || e->flap)
            continue;
        /* (into the room: where the black rises to) */
        {
            float x = g_ends[e->b][0] - g_ends[e->a][0], z = g_ends[e->b][2] - g_ends[e->a][2], length = max(1e-3f, hypotf(x, z)), near_ = 1e9f, turn = 1;
            for (k = 0; k < g_edge_count; k++)
                if (g_edges[k].rising && !g_edges[k].line && (g_edges[k].a == e->a || g_edges[k].b == e->a || g_edges[k].a == e->b || g_edges[k].b == e->b))
                {
                    const float *v = g_ends[g_ends[g_edges[k].a][1] > g_ends[g_edges[k].b][1] ? g_edges[k].a : g_edges[k].b];
                    float d = (v[0] - g_ends[e->a][0]) * -z / length + (v[2] - g_ends[e->a][2]) * x / length;
                    if (fabsf(d) > 5 && fabsf(d) < near_)
                        near_ = fabsf(d), turn = d > 0 ? 1.0f : -1.0f;
                }
            e->side[0] = -z / length * turn, e->side[1] = x / length * turn;
        }
        e->line = GUIDE_LINE;
        /* (and the end of a flap that runs back to it) */
        for (k = 0; k < g_edge_count; k++)
            if (g_edges[k].flap == 1 && !g_edges[k].rising && !g_edges[k].line && (g_edges[k].a == e->a || g_edges[k].b == e->a || g_edges[k].a == e->b || g_edges[k].b == e->b) && Long(&g_edges[k]) > 1)
                g_edges[k].line = GUIDE_LINE, g_edges[k].back = 1;
    }
    for (i = 0; i < g_edge_count; i++)
        if (g_edges[i].line == FLAP_LINE)
            g_edges[i].line = GUIDE_LINE;
    for (i = 0; i < g_edge_count; i++)
        memset(g_edges[i].far_, 0, sizeof g_edges[i].far_), g_edges[i].hit = 0;
    for (k = n = 0; k < g_edge_count; k++)
        if (g_edges[k].line == guide && n < MOST_GUIDES)
        {
            const float *a = g_ends[g_edges[k].a], *b = g_ends[g_edges[k].b];
            float length = max(1, hypotf(b[0] - a[0], b[2] - a[2]));
            guides[n].of = k, guides[n].x = a[0], guides[n].z = a[2], guides[n].y = a[1], guides[n].rise = (b[1] - a[1]) / length, guides[n].length = length;
            guides[n].way[0] = (b[0] - a[0]) / length, guides[n].way[1] = (b[2] - a[2]) / length, guides[n].side[0] = g_edges[k].side[0], guides[n].side[1] = g_edges[k].side[1], n++;
        }
    for (i = 0; i < g_post_count; i++)
    {
        float best = 1e9f, out = 0;
        int of = -1;
        for (k = 0; k < n; k++)
        {
            float px = g_posts[i].x - guides[k].x, pz = g_posts[i].z - guides[k].z, d = px * guides[k].side[0] + pz * guides[k].side[1], t = px * guides[k].way[0] + pz * guides[k].way[1], past = max(0, max(-t, t - guides[k].length)), away = d * d + past * past;
            if (d < -24 || d > 92 || past > 20 || away >= best)
                continue;
            best = away, of = guides[k].of, out = g_posts[i].y < guides[k].y + guides[k].rise * max(0, min(guides[k].length, t)) - NEAR_TOP ? -1 : d;
        }
        /* (what lies behind the edge nearest to it stands out nowhere, nor does what is lower: the stones of an arch are not those of the wall beside it) */
        if (of >= 0 && out >= 0)
            g_edges[of].far_[min(47, (int)(out / 2))]++, g_edges[of].hit++;
    }
    for (i = 0; i < g_edge_count; i++)
    {
        Edge *e = &g_edges[i];
        int sum = 0;
        if (e->line != guide)
            continue;
        /* (a chip of stone or two that stand out farther are let be; so short a piece of the line says little) */
        if (e->hit < 12 || Long(e) < 12)
            e->hit = 0;
        for (k = 47; k > 0 && (sum += e->far_[k]) < 6; k--)
            ;
        e->out = e->hit ? k * 2 + 2 + STANDS_OUT : 0;
        if (e->back)
            e->hit = 1, e->out = STANDS_OUT;
        else if (e->hit && max(g_ends[e->a][1], g_ends[e->b][1]) < low + 8 && (fabsf(e->side[0]) < 0.14f || fabsf(e->side[1]) < 0.14f))
        {
            float at = (g_ends[e->a][0] + g_ends[e->b][0]) / 2 * e->side[0] + (g_ends[e->a][2] + g_ends[e->b][2]) / 2 * e->side[1] + 300;
            e->out = Evenly(at + e->out, kind, at) - at;
        }
    }
#ifdef VAULT_DEBUG
    for (i = 0; i < g_edge_count; i++)
        if (g_edges[i].line == guide)
        {
            const Edge *e = &g_edges[i];
            printf("   edge (%.0f,%.0f)-(%.0f,%.0f) side %.2f %.2f hit %d out %.0f:", g_ends[e->a][0], g_ends[e->a][2] + 300, g_ends[e->b][0], g_ends[e->b][2] + 300, e->side[0], e->side[1], e->hit, e->out);
            for (k = 0; k < 48; k++)
                printf(" %d", e->far_[k]);
            printf("\n");
        }
#endif
    memset(used, 0, sizeof used);
    while ((n = Follow(guide, 0, used, ends, by)) > 1)
    {
        int closed = ends[0] == ends[n - 1], sheet = 0;
        float near_ = 1e9f;
        if (!NewLine(band))
            return;
        for (k = 0; k < n - 1; k++)
            if (!g_edges[by[k]].hit)
            {
                /* (nothing stands before it: as the nearest of its neighbours) */
                int before, after;
                for (before = k; before >= 0 && !g_edges[by[before]].hit; before--)
                    ;
                for (after = k; after < n - 1 && !g_edges[by[after]].hit; after++)
                    ;
                if (before >= 0 && g_edges[by[before]].back)
                    before = -1;
                if (after < n - 1 && g_edges[by[after]].back)
                    after = n - 1;
                g_edges[by[k]].out = before < 0 && after >= n - 1 ? 12 : before < 0 ? g_edges[by[after]].out : after >= n - 1 ? g_edges[by[before]].out : max(g_edges[by[before]].out, g_edges[by[after]].out);
            }
        for (i = 0; i < n; i++)
        {
            const Edge *e = &g_edges[by[i ? i - 1 : closed ? n - 2 : 0]], *f = &g_edges[by[i < n - 1 ? i : closed ? 0 : n - 2]];
            const float *v = g_ends[ends[i]];
            float cross = e->side[0] * f->side[1] - e->side[1] * f->side[0], ce = v[0] * e->side[0] + v[2] * e->side[1] + e->out, cf = v[0] * f->side[0] + v[2] * f->side[1] + f->out, x = v[0], z = v[2], sx = e->side[0] + f->side[0],
                  sz = e->side[1] + f->side[1], length = max(0.2f, hypotf(sx, sz)), out = max(e->out, f->out), back[2], top;
            if (fabsf(cross) > 0.2f)
                x = (ce * f->side[1] - cf * e->side[1]) / cross, z = (e->side[0] * cf - f->side[0] * ce) / cross;
            /* (round a gentle bend, and where a sharp corner would be drawn out for ever) */
            if (!(fabsf(cross) > 0.2f) || hypotf(x - v[0], z - v[2]) > 2.1f / length * out + 4)
                x = v[0] + sx / length * out * min(1.5f, 2 / length), z = v[2] + sz / length * out * min(1.5f, 2 / length);
            back[0] = x - sx / length * max(THICK, out), back[1] = z - sz / length * max(THICK, out);
            top = Highest(x - sx / length * 13, z - sz / length * 13, 11, 11);
            /* where it meets the piece beside it, it is where that one's is, and its lower side runs straight back */
            if ((i == 0 || i == n - 1) && !closed && g_front[kind] > 0)
            {
                float line_x = min(fabsf(fabsf(v[0]) - 300), fabsf(fabsf(v[0]) - 150)), line_z = min(fabsf(fabsf(v[2]) - 300), fabsf(fabsf(v[2]) - 150));
                int on_x = line_x < 12 && (line_z >= 12 || fabsf(sz) >= fabsf(sx)), on_z = line_z < 12 && !on_x;
                float from_z = FrontOf(kind, 300 - fabsf(v[2])), from_x = FrontOf(kind, 300 - fabsf(v[0]));
                if (on_x && fabsf(z) > 130)
                {
                    x = fabsf(fabsf(v[0]) - 300) < 12 ? (v[0] > 0 ? 300.0f : -300.0f) : (v[0] > 0 ? 150.0f : -150.0f), z = z > 0 ? 300 - from_z : from_z - 300;
                    back[0] = x, back[1] = z > 0 ? min(300, z + max(THICK, out)) : max(-300, z - max(THICK, out));
                }
                else if (on_z && fabsf(x) > 130)
                {
                    z = fabsf(fabsf(v[2]) - 300) < 12 ? (v[2] > 0 ? 300.0f : -300.0f) : (v[2] > 0 ? 150.0f : -150.0f), x = x > 0 ? 300 - from_x : from_x - 300;
                    back[1] = z, back[0] = x > 0 ? min(300, x + max(THICK, out)) : max(-300, x - max(THICK, out));
                }
            }
            Place(band, x, z, Foot(v[1], top, kind), back[0], back[1]);
        }
        Forth(band), Fewer(band);
        /* the sheet that rises from beside it */
        for (i = 0; i < g_end_count; i++)
            if (g_sheet[i])
                for (k = 0; k < n; k++)
                    if (hypotf(g_ends[i][0] - g_ends[ends[k]][0], g_ends[i][2] - g_ends[ends[k]][2]) < near_)
                        near_ = hypotf(g_ends[i][0] - g_ends[ends[k]][0], g_ends[i][2] - g_ends[ends[k]][2]), sheet = g_sheet[i];
        if (corner)
        {
            /* a corner that stands into the room: the vault is up along the two inner sides of its square */
            Legs(band, kind, 1);
            band->corner = 1;
        }
        else if (inner && Legs(band, kind, 0))
            ;
        else if (sheet)
            Highs(band, sheet);
    }
}

/* The black of one piece (a wall aslant, GEWS_UWA01 +TCD01) lies half a metre beside it: from above nobody sees that. A piece that fills a cell goes from edge to edge */
static void Aside(int corners, float moved[2])
{
    int i, k;
    for (k = 0; k < 2; k++)
    {
        float lo = 1e9f, hi = -1e9f, by;
        for (i = 0; i < corners; i++)
            lo = min(lo, g_black[i].p[k * 2]), hi = max(hi, g_black[i].p[k * 2]);
        by = 300 - hi;
        moved[k] = fabsf(hi - lo - 600) < 5 && fabsf(by) > 5 && fabsf(by) < 80 ? by : 0;
        for (i = 0; i < corners && moved[k] != 0; i++)
            g_black[i].p[k * 2] += moved[k];
    }
}

static const Band *BandOf(const Wall *wall)
{
    int i, corners;
    float low = 0;
    Band *band;
    char what = (char)toupper(wall->name[1]), sort = (char)toupper(wall->name[2]);
    for (i = 0; i < g_band_count; i++)
        if (g_bands[i].model == wall->model)
            return &g_bands[i];
    if (g_band_count == MOST_BANDS)
        return NULL;
    band = &g_bands[g_band_count++];
    memset(band, 0, sizeof *band);
    band->model = wall->model;
    if (wall->name[0] != '+' || (what != 'W' && what != 'C' && what != 'T'))
        return band;
    corners = BlackOf(wall->model);
    if (what == 'T')
        Aside(corners, band->moved);
    if (corners)
        low = Parts(g_black, corners);
    if (!(low > 100 && low < 900))
        return band;
    /* (an arch, a corner, a wall aslant or one that ends in the room: every stone of it) */
    for (i = 0; i < g_edge_count && !((g_edges[i].line == FLAP_LINE || g_edges[i].line == FOOT_LINE) && max(g_ends[g_edges[i].a][1], g_ends[g_edges[i].b][1]) > low + 8); i++)
        ;
    Posts(wall->model, low - NEAR_TOP, i < g_edge_count || what == 'T' || (what == 'C' ? sort == 'I' || sort == 'O' : sort == 'L' || sort == 'R'));
    if (what == 'W' && (sort == 'L' || sort == 'R'))
        Stub(band, wall->kind, sort == 'L');
    else if (what == 'W')
        Along(band, wall->kind, low, -150, 150, 0);
    else if (what == 'C' && (sort == 'L' || sort == 'R'))
        Along(band, wall->kind, low, -300, -150, sort == 'R');
    else
        Beside(band, wall->kind, what == 'C' && sort == 'O', what == 'C' && sort == 'I', low);
    /* (behind a wall aslant is the corner of the cell: over a niche in it, over stairs that go up in it, the lower side of the band goes on to there) */
    for (i = 0; what == 'T' && sort == 'C' && band->lines == 1 && i < band->count[0]; i++)
        if (i && i < band->count[0] - 1)
            band->at[i].back_x = band->at[i].back_z = -300;
    /* (one that is not understood stays as the game has it) */
    for (i = 0; i < band->lines; i++)
        if (band->count[i] < 2 || !band->high_count[i])
            band->lines = 0;
    g_band_lines += band->lines;
    g_band_none += !band->lines;
    return band;
}

/* ------------------------------------------------------------------ a cell */

static void Across(const float *a, const float *b, const float *c, float *to)
{
    float u[3], v[3];
    int k;
    for (k = 0; k < 3; k++)
        u[k] = b[k] - a[k], v[k] = c[k] - a[k];
    for (k = 0; k < 3; k++)
        to[k] = u[(k + 1) % 3] * v[(k + 2) % 3] - u[(k + 2) % 3] * v[(k + 1) % 3];
}

/* a face of three corners, seen from below or from the side n points to; how its picture lies: by the axes of the level, along the wall and up from it */
static int Triangle(int out, const float *a, const float *b, const float *c, const float *n, const float (*uv)[2], int smooth)
{
    float cross[3];
    const float *p[3];
    int k, turned;
    if (out + 3 > VAULT_CORNERS)
        return out;
    Across(a, b, c, cross);
    if (cross[0] * cross[0] + cross[1] * cross[1] + cross[2] * cross[2] < 1)
        return out;
    turned = cross[0] * n[0] + cross[1] * n[1] + cross[2] * n[2] < 0;
    p[0] = a, p[1] = turned ? c : b, p[2] = turned ? b : c;
    for (k = 0; k < 3; k++, out++)
        memcpy(g_points[out].p, p[k], 12), memcpy(g_uv[out], uv[turned && k ? 3 - k : k], 8);
    g_smooth[out / 3 - 1] = smooth;
    return out;
}

static int Face(int out, const float *a, const float *b, const float *c, const float *d, const float *n, const float (*uv)[2], int smooth)
{
    const float other[3][2] = {{uv[0][0], uv[0][1]}, {uv[2][0], uv[2][1]}, {uv[3][0], uv[3][1]}};
    return Triangle(Triangle(out, a, b, c, n, uv, smooth), a, c, d, n, (const float(*)[2])other, smooth);
}

/* which round faces one that rises this way belongs to: two that look some 45 degrees apart or less have one in common, two walls that meet in a corner have none */
static int Sides(float x, float z)
{
    float turn = atan2f(z, x);
    int k, bits = 0;
    for (k = 0; k < 8; k++)
        if (cosf(turn - k * 0.78539816f) > 0.86f)
            bits |= 1 << k;
    return bits;
}

/* the picture on what rises: its courses lie level, the first of them begins where the bands of its kind end */
static float Up(const Kind *kind, float y) { return kind->course[1] > 0 ? kind->course[0] - (y - g_foot[kind - Kinds] - TALL) * 1.2f / kind->tall : -y * 1.2f / kind->tall; }

/* a face of what rises, a, b, c in the axes of the cell; turn: 1 - a x b points into the room, -1 - away from it, 0 - it is seen from below (one that stands nearly upright may hang over a little) */
static int Rising(int out, const Cell *cell, const Kind *kind, const float *a, const float *b, const float *c, float turn)
{
    const float *p[3];
    float normal[3], uv[3][2], length;
    int k;
    p[0] = a, p[1] = b, p[2] = c;
    Across(a, b, c, normal);
    length = sqrtf(normal[0] * normal[0] + normal[1] * normal[1] + normal[2] * normal[2]);
    if (!(length > 1))
        return out;
    if (turn == 0)
        turn = normal[1] > 0 ? -1.0f : 1.0f;
    for (k = 0; k < 3; k++)
        normal[k] *= turn;
    for (k = 0; k < 3; k++)
        if (fabsf(normal[1]) > 0.97f * length)
            uv[k][0] = (p[k][0] + cell->place[0]) / kind->wide, uv[k][1] = (p[k][2] + cell->place[2]) / kind->tall;
        else
            uv[k][0] = (fabsf(normal[0]) > fabsf(normal[2]) ? p[k][2] + cell->place[2] : p[k][0] + cell->place[0]) / kind->wide, uv[k][1] = Up(kind, p[k][1]);
    return Triangle(out, a, b, c, normal, (const float(*)[2])uv, Sides(normal[0], normal[2]));
}

/* the upper edge of a band over its lower one, at a place of the level whose top is flat; under the foot of a hill there is hardly room for one, and the sun finds whatever stands upright there */
static float Upper(float y, float flat, float x, float z)
{
    float lower = min(0, Rise(x, z));
    return y + max(lower < 0 ? 2 : 8, min(TALL, (flat + lower - y) * 0.4f));
}

/* the top of one piece, into the axes of the cell */
static int Bands(const Cell *cell, const Kind *kind, float flat, const Wall *wall, const Band *band, int out)
{
    static const float down[3] = {0, -1, 0};
    const float *way = wall->way;
    int line, i, j, k;
    for (line = 0; line < band->lines; line++)
    {
        float front[MOST_STOPS][3], top[MOST_STOPS][3], back[MOST_STOPS][3], high[MOST_HIGH][3], was[2] = {0, 0};
        int n = band->count[line], m = band->high_count[line], bit = 0;
        float seen = 0;
        for (i = 0; i < n; i++)
        {
            const Stop *s = &band->at[band->first[line] + i];
            for (k = 0; k < 3; k += 2)
                front[i][k] = top[i][k] = s->x * way[k] + s->z * way[6 + k], back[i][k] = s->back_x * way[k] + s->back_z * way[6 + k];
            front[i][1] = back[i][1] = s->y;
            top[i][1] = Upper(s->y, flat, front[i][0] + cell->place[0], front[i][2] + cell->place[2]);
        }
        for (i = 0; i < m; i++)
        {
            const float *h = band->high[band->high_first[line] + i];
            for (k = 0; k < 3; k += 2)
                high[i][k] = h[0] * way[k] + h[1] * way[6 + k];
            high[i][1] = flat + Rise(high[i][0] + cell->place[0], high[i][2] + cell->place[2]);
        }
        /* (which side of the sheet the room is on: away from where the lower faces of the bands end) */
        for (i = 0; i + 1 < n; i++)
        {
            float x = front[i + 1][0] - front[i][0], z = front[i + 1][2] - front[i][2];
            seen += hypotf(x, z) * ((back[i][0] + back[i + 1][0] - front[i][0] - front[i + 1][0]) * -z + (back[i][2] + back[i + 1][2] - front[i][2] - front[i + 1][2]) * x > 0 ? -1 : 1);
        }
        /* the vault from the band's upper edge to where it is up: always the shorter way across */
        for (i = j = 0; i < n - 1 || j < m - 1;)
        {
            float on = i < n - 1 ? hypotf(top[i + 1][0] - high[j][0], top[i + 1][2] - high[j][2]) : 1e9f, up = j < m - 1 ? hypotf(top[i][0] - high[j + 1][0], top[i][2] - high[j + 1][2]) : 1e9f;
            out = Rising(out, cell, kind, top[i], on < up ? top[i + 1] : high[j + 1], high[j], seen < 0 ? -1.0f : 1.0f);
            on < up ? i++ : j++;
        }
        for (i = 0; i + 1 < n; i++)
        {
            float x = front[i + 1][0] - front[i][0], z = front[i + 1][2] - front[i][2], length = hypotf(x, z), side[3], uv[4][2], from, to, low, lower;
            if (length < 0.5f)
            {
                /* (a step in its lower side: closed, whichever way one looks) */
                float across[3] = {back[i][2] - front[i][2], 0, front[i][0] - back[i][0]}, other[3] = {-across[0], 0, -across[2]};
                for (k = 0; k < 4; k++)
                    uv[k][0] = (cell->place[0] + cell->place[2] + (k > 1 ? hypotf(across[0], across[2]) : 0)) / kind->wide, uv[k][1] = -(k == 1 || k == 2 ? front[i + 1][1] : front[i][1]) / kind->tall;
                if (fabsf(front[i + 1][1] - front[i][1]) > 0.3f)
                    out = Face(out, front[i], front[i + 1], back[i + 1], back[i], across, (const float(*)[2])uv, 0x400000), out = Face(out, front[i], front[i + 1], back[i + 1], back[i], other, (const float(*)[2])uv, 0x400000);
                continue;
            }
            x /= length, z /= length;
            /* (the room is on one hand all along it) */
            side[0] = seen < 0 ? z : -z, side[1] = 0, side[2] = seen < 0 ? -x : x;
            /* (round a gentle bend it is one face) */
            if (i && was[0] * side[0] + was[1] * side[2] < 0.8f)
                bit = (bit + 1) % 4;
            was[0] = side[0], was[1] = side[2];
            if (fabsf(x) > 0.05f && fabsf(z) > 0.05f)
                from = 0, to = length / kind->wide;
            else
                from = (fabsf(x) > fabsf(z) ? cell->place[0] + front[i][0] : cell->place[2] + front[i][2]) / kind->wide, to = (fabsf(x) > fabsf(z) ? cell->place[0] + front[i + 1][0] : cell->place[2] + front[i + 1][2]) / kind->wide;
            /* (its front is one course of stones) */
            low = lower = kind->course[1];
            uv[0][0] = uv[3][0] = from, uv[1][0] = uv[2][0] = to;
            uv[2][1] = uv[3][1] = kind->course[0];
            if (!(kind->course[1] > 0))
                low = -front[i][1] / kind->tall, lower = -front[i + 1][1] / kind->tall, uv[2][1] = -top[i + 1][1] / kind->tall, uv[3][1] = -top[i][1] / kind->tall;
            uv[0][1] = low, uv[1][1] = lower;
            out = Face(out, front[i], front[i + 1], top[i + 1], top[i], side, (const float(*)[2])uv, 0x100 << bit);
            /* its lower side, back into the wall, over a niche to its end, over a doorway to the next cell */
            uv[2][1] = lower + hypotf(back[i + 1][0] - front[i + 1][0], back[i + 1][2] - front[i + 1][2]) / kind->tall, uv[3][1] = low + hypotf(back[i][0] - front[i][0], back[i][2] - front[i][2]) / kind->tall;
            out = Face(out, front[i], front[i + 1], back[i + 1], back[i], down, (const float(*)[2])uv, 0x1000 << bit);
        }
    }
    return out;
}

/* 1 - the game has given a cell no black, but a piece of its walls has it still (a sewer's mouth, whose black has another name): that is all of its top */
static int Alone(const Cell *cell)
{
    int i;
    for (i = cell->thing || cell->own ? -1 : g_wall_first[cell->number]; i >= 0; i = g_wall_next[i])
        if (BandOf(&g_walls[i]) && BandOf(&g_walls[i])->lines)
            return 1;
    return 0;
}

/* Where the bands of two pieces meet. A thick wall beside a thin one, a pillar in a corner, a door that is higher than the wall beside it: the band makes a step there, and the step has a side. An end of a band: on which
 * side of its cell the wall is (axis 0 - X, 2 - Z; side), where that side lies, where along it; how far out from it the band stands, how low it hangs, where the vault is up. other - what it meets, when it is not alike */
typedef struct { int edge, along, cell, wall, next, other; signed char axis, side; float front, low, up; } Joint;
static Joint *g_joints;
static int *g_joint_first;
static int g_joint_count, g_steps, g_loose;

static int Order(const void *a, const void *b)
{
    const Joint *p = &g_joints[*(const int *)a], *q = &g_joints[*(const int *)b];
    int d = p->edge != q->edge ? p->edge - q->edge : p->along != q->along ? p->along - q->along : p->axis != q->axis ? p->axis - q->axis : p->side - q->side;
    return d ? d : *(const int *)a - *(const int *)b;
}

static void Joints(void)
{
    int most = 0, i, line, k, *order;
    g_joint_count = g_steps = g_loose = 0;
    for (i = 0; i < g_wall_count; i++)
        most += BandOf(&g_walls[i]) ? 2 * BandOf(&g_walls[i])->lines : 0;
    g_joints = (Joint *)malloc(max(1, most) * sizeof(Joint)), order = (int *)malloc(max(1, most) * sizeof(int));
    g_joint_first = (int *)malloc((size_t)g_across * g_down * sizeof(int));
    if (!g_joints || !order || !g_joint_first)
    {
        free(g_joints), free(order), free(g_joint_first);
        g_joints = NULL, g_joint_first = NULL;
        return;
    }
    for (i = 0; i < g_across * g_down; i++)
        g_joint_first[i] = -1;
    for (i = 0; i < g_wall_count; i++)
    {
        const Band *band = BandOf(&g_walls[i]);
        const float *way = g_walls[i].way;
        int cell = g_walls[i].cell;
        float middle[2] = {(cell % g_across - g_across / 2) * 600.0f + 300, (cell / g_across - g_down / 2) * 600.0f + 300};
        for (line = 0; band && line < band->lines && g_joint_count + 2 <= most; line++)
            for (k = 0; k < 2; k++)
            {
                const Stop *s = &band->at[band->first[line] + (k ? band->count[line] - 1 : 0)];
                const float *h = band->high[band->high_first[line] + (k ? band->high_count[line] - 1 : 0)];
                float at[2] = {s->x * way[0] + s->z * way[6], s->x * way[2] + s->z * way[8]}, back[2] = {s->back_x * way[0] + s->back_z * way[6], s->back_x * way[2] + s->back_z * way[8]}, up[2] = {h[0] * way[0] + h[1] * way[6], h[0] * way[2] + h[1] * way[8]};
                int can[2], n;
                Joint *to = &g_joints[g_joint_count];
                /* (it ends where pieces meet: at the edge of the cell, at 150 cm from it; a wall that ends in the room meets its other face there) */
                for (n = 0; n < 2; n++)
                    can[n] = (fabsf(fabsf(at[1 - n]) - 150) < 2 || fabsf(fabsf(at[1 - n]) - 300) < 2) && fabsf(at[n]) < 296;
                if (!can[0] && !can[1])
                    continue;
                n = can[0] && can[1] ? fabsf(back[1] - at[1]) > fabsf(back[0] - at[0]) : can[1];
                to->axis = (signed char)(2 * n), to->side = back[n] > at[n] ? 1 : -1;
                to->edge = (int)floorf(middle[n] + to->side * 300 + 0.5f), to->along = (int)floorf((middle[1 - n] + at[1 - n]) / 150 + 0.5f);
                to->front = 300 - to->side * at[n], to->low = s->y, to->up = 300 - to->side * up[n];
                to->cell = cell, to->wall = i, to->other = to->next = -1;
                order[g_joint_count] = g_joint_count;
                g_joint_count++;
            }
    }
    for (i = 0; i < g_count; i++)
        if (Alone(&g_cells[i]))
        {
            /* (its pieces tell) */
            memset(SIDES_OF(g_cells[i].number), NO_TOP, 16);
            for (k = g_wall_first[g_cells[i].number]; k >= 0; k = g_wall_next[k])
            {
                const float *way = g_walls[k].way;
                int corners = BlackOf(g_walls[k].model), q;
                float flat = 0;
                for (q = 0; q < corners; q++)
                {
                    const float x = g_black[q].p[0], z = g_black[q].p[2];
                    flat = max(flat, g_black[q].p[1]);
                    g_black[q].p[0] = x * way[0] + z * way[6], g_black[q].p[2] = x * way[2] + z * way[8];
                }
                for (q = 0; q < corners; q++)
                {
                    const float *a = g_black[q].p, *b = g_black[q % 3 == 2 ? q - 2 : q + 1].p;
                    SideAt(g_cells[i].number, a, a[1] > flat - 3, b, b[1] > flat - 3);
                }
            }
        }
    qsort(order, g_joint_count, sizeof(int), Order);
    for (i = 0; i < g_joint_count; i++)
    {
        Joint *a = &g_joints[order[i]], *b = i + 1 < g_joint_count ? &g_joints[order[i + 1]] : NULL;
        if (!b || a->edge != b->edge || a->along != b->along || a->axis != b->axis || a->side != b->side || g_room_of[a->cell] != g_room_of[b->cell])
        {
            g_loose++;
            a->next = g_joint_first[a->cell], g_joint_first[a->cell] = (int)(a - g_joints);
#ifdef VAULT_DEBUG
            {
                int o = a->axis ? 0 : 2, c = a->cell % g_across, r = a->cell / g_across, far_ = (a->along * 150 - (o ? r - g_down / 2 : c - g_across / 2) * 600) / 300, c1 = c + (o ? 0 : far_ - 1), r1 = r + (o ? far_ - 1 : 0), other = r1 * g_across + c1;
                printf("loose %s cell %d,%d side %d axis %d along %d front %.0f low %.0f meets %d,%d %s\n", g_walls[a->wall].name, c, r, a->side, a->axis, a->along, a->front, a->low, c1, r1, abs(a->along * 150 - (o ? r - g_down / 2 : c - g_across / 2) * 600 - 300) != 300 ? "its own cell" : c1 < 0 || r1 < 0 || c1 >= g_across || r1 >= g_down ? "outside" : !g_room_of[other] ? "no cell" : g_room_of[other] != g_room_of[a->cell] ? "another room" : OfThings(other) ? "cave" : "walls");
            }
#endif
            continue;
        }
        i++;
        if (fabsf(a->front - b->front) < 1.5f && fabsf(a->low - b->low) < 1.5f && fabsf(a->up - b->up) < 4)
            continue;
#ifdef VAULT_DEBUG
        printf("step %s %s cells %d,%d %d,%d front %.0f %.0f low %.0f %.0f up %.0f %.0f\n", g_walls[a->wall].name, g_walls[b->wall].name, a->cell % g_across, a->cell / g_across, b->cell % g_across, b->cell / g_across, a->front, b->front, a->low, b->low, a->up, b->up);
#endif
        a->other = (int)(b - g_joints), a->next = g_joint_first[a->cell], g_joint_first[a->cell] = (int)(a - g_joints);
        g_steps++;
    }
    free(order);
}

/* the edge of a band and of the vault that springs from it where it ends: the band's lower and upper edge, where the vault is up; in the axes of the cell */
static void Profile(const Joint *of, const Cell *cell, float flat, float p[3][3])
{
    int n = of->axis, o = 2 - n, q;
    for (q = 0; q < 3; q++)
        p[q][o] = of->along * 150.0f - cell->place[o], p[q][n] = of->side * (300 - (q == 2 ? of->up : of->front));
    p[0][1] = of->low, p[1][1] = Upper(of->low, flat, p[1][0] + cell->place[0], p[1][2] + cell->place[2]);
    p[2][1] = flat + Rise(p[2][0] + cell->place[0], p[2][2] + cell->place[2]);
}

/* an upright stone across the end of a band, by its corners one after another; way - along the wall, which way it is seen from; both - from the other side too */
static int Across4(int out, const Cell *cell, const Kind *kind, int n, const float (*p)[3], int corners, float way, int both)
{
    float uv[3][2], normal[3] = {0, 0, 0};
    int i, k, q;
    for (k = 0; k <= both; k++)
        for (i = 1; i + 1 < corners; i++)
        {
            int of[3] = {0, i, i + 1};
            for (q = 0; q < 3; q++)
                uv[q][0] = (p[of[q]][n] + cell->place[n]) / kind->wide, uv[q][1] = Up(kind, p[of[q]][1]);
            normal[2 - n] = k ? -way : way;
            out = Triangle(out, p[0], p[i], p[i + 1], normal, (const float(*)[2])uv, 0x4000000 << k);
        }
    return out;
}

/* The ends of the bands of a cell that do not go on as they are. Where another meets it that is not alike: from the one's edge to the other's. Where it meets nothing at the side of the cell: a cave goes on there
 * with the black as the game has it, higher - from the edge of the vault up to that; or it is the end of all tops - from the edge down to the top of the wall that stands there */
static int Steps(int out, const Cell *cell, const Kind *kind, float flat)
{
    int i, q;
    for (i = g_joint_first ? g_joint_first[cell->number] : -1; i >= 0; i = g_joints[i].next)
    {
        const Joint *of = &g_joints[i];
        int n = of->axis, o = 2 - n, side, place, c, r, other, there;
        float p[3][3], four[5][3], away;
        Profile(of, cell, flat, p);
        away = p[0][o] > 0 ? 1.0f : -1.0f;
        if (of->other >= 0)
        {
            float to[3][3];
            Profile(&g_joints[of->other], cell, flat, to);
            for (q = 0; q < 2; q++)
            {
                memcpy(four[0], p[q], 12), memcpy(four[1], p[q + 1], 12), memcpy(four[2], to[q + 1], 12), memcpy(four[3], to[q], 12);
                out = Across4(out, cell, kind, n, (const float(*)[3])four, 4, away, 1);
            }
            continue;
        }
        if (fabsf(p[0][o]) < 298 || of->front > 170)
            continue;
        /* (the side it ends at, the place along that) */
        side = o == 0 ? (away > 0 ? 3 : 1) : (away > 0 ? 2 : 0), place = of->side > 0 ? 3 : 0;
        c = cell->number % g_across + (side == 3) - (side == 1), r = cell->number / g_across + (side == 2) - (side == 0), other = r * g_across + c;
        there = c < 0 || r < 0 || c >= g_across || r >= g_down || g_room_of[other] != g_room_of[cell->number] ? NO_TOP : SIDES_OF(other)[4 * (side ^ 2) + place];
        if (there == LEVEL_TOP)
            continue;           /* (Ledges, of that one) */
        if (there != NO_TOP)
        {
            memcpy(four[0], p[0], 12), memcpy(four[1], p[2], 12), memcpy(four[2], p[1], 12), memcpy(four[3], p[0], 12), memcpy(four[4], p[0], 12);
            four[0][n] = four[4][n] = of->side * 300.0f, four[0][1] += UNDER_TOP + 2;
            out = Across4(out, cell, kind, n, (const float(*)[3])four, 5, away, 0);
        }
        else
        {
            memcpy(four[0], p[2], 12), memcpy(four[1], p[1], 12), memcpy(four[2], p[0], 12), memcpy(four[3], p[2], 12);
            four[3][1] = p[0][1];
            out = Across4(out, cell, kind, n, (const float(*)[3])four, 4, -away, 0);
        }
    }
    return out;
}

static const float Inwards[4][3] = {{0, 0, 1}, {1, 0, 0}, {0, 0, -1}, {-1, 0, 0}};

/* how low a stone at a side of a cell must hang to be behind the rocks there, from - to by 30 cm; 0 - nothing stands there */
static float Hidden(int cell, int side, int from, int to)
{
    const float *crest = &g_crests[(cell * 4 + side) * CREST];
    float low = 1e9f;
    int c;
    for (c = max(0, from); c <= min(CREST - 1, to); c++)
        if (crest[c] > 100)
            low = min(low, crest[c]);
    return low > 1e8f ? 0 : low - 40;
}

/* a stone that stands upright at a side of the cell, t0 - t1 along it, y0 and y1 its upper edge there; from - which way it is seen: 0 - from the cell, 2 - from beyond that side */
static int Upright(int out, const Cell *cell, const Kind *kind, int side, float t0, float t1, float y0, float y1, float low, int from)
{
    int axis = side & 1 ? 2 : 0, c;
    float p[4][3], uv[4][2];
    for (c = 0; c < 4; c++)
    {
        p[c][axis] = c == 0 || c == 3 ? t0 : t1, p[c][2 - axis] = side < 2 ? -300.0f : 300.0f, p[c][1] = c < 2 ? low : c == 2 ? y1 : y0;
        uv[c][0] = (cell->place[axis] + p[c][axis]) / kind->wide, uv[c][1] = Up(kind, p[c][1]);
    }
    return Face(out, p[0], p[1], p[2], p[3], Inwards[side ^ from], (const float(*)[2])uv, 0x800000 << (side ^ from));
}

/* the cell beyond a side, if it is one of some room; -1 - it is not */
static int Beyond(const Cell *cell, int side)
{
    int c = cell->number % g_across + (side == 3) - (side == 1), r = cell->number / g_across + (side == 2) - (side == 0);
    return c >= 0 && r >= 0 && c < g_across && r < g_down && g_room_of[r * g_across + c] ? r * g_across + c : -1;
}

/* round a cell of things: from where the black ends down to behind the rocks */
static int Behind(const Cell *cell, const Kind *kind, int corners, int out)
{
    int i, k, q;
    if (corners < 3)
        return out;
    Parts(g_from, corners);
    for (i = 0; i < g_edge_count; i++)
    {
        const float *a = g_ends[g_edges[i].a], *b = g_ends[g_edges[i].b];
        if (g_edges[i].line != FOOT_LINE)
            continue;
        for (k = 0; k < 4; k++)
        {
            /* (axis - along the side, across - towards it) */
            int axis = k & 1 ? 2 : 0, across = 2 - axis;
            float edge = k < 2 ? -300.0f : 300.0f, from = min(a[axis], b[axis]), to = max(a[axis], b[axis]);
            if (fabsf(a[across] - edge) > 3 || fabsf(b[across] - edge) > 3 || to - from < 10)
                continue;
            /* by 60 cm; where nothing stands it is a lintel over the way */
            for (q = max(0, (int)((from + 300) / 60)); q < 10 && q * 60 - 300 < to - 1; q++)
            {
                float t0 = max(from, q * 60.0f - 300), t1 = min(to, q * 60.0f - 240), y0, y1, low = Hidden(cell->number, k, q * 2 - 1, q * 2 + 2);
                y0 = a[1] + (b[1] - a[1]) * (t0 - a[axis]) / (b[axis] - a[axis]), y1 = a[1] + (b[1] - a[1]) * (t1 - a[axis]) / (b[axis] - a[axis]);
                low = low > 0 ? min(low, min(y0, y1) - 40) : min(y0, y1) - 25;
                out = Upright(out, cell, kind, k, t0, t1, y0 + 1, y1 + 1, low, 0);
                if (Beyond(cell, k) >= 0)
                    out = Upright(out, cell, kind, k, t0, t1, y0 + 1, y1 + 1, low, 2);
            }
        }
    }
    return out;
}

/* 1 - a cell that is none, a well in the midst of a room: on all four of its sides the tops of that room are level */
static int Well(int c, int r, DWORD room)
{
    static const BYTE all[4] = {LEVEL_TOP, LEVEL_TOP, LEVEL_TOP, LEVEL_TOP};
    int k;
    for (k = 0; k < 4; k++)
    {
        int c1 = c + (k == 3) - (k == 1), r1 = r + (k == 2) - (k == 0);
        if (c1 < 0 || r1 < 0 || c1 >= g_across || r1 >= g_down || g_room_of[r1 * g_across + c1] != room || memcmp(SIDES_OF(r1 * g_across + c1) + 4 * (k ^ 2), all, 4))
            return 0;
    }
    return 1;
}

/* A side where the top of a cell is level to its very end (beside a corner: goes down along it) and that of its neighbour is not, or there is none: a wall stands there that belongs to the neighbour alone (a cave broken
 * into a passage), or the level ends. From the one down to the other. Over a well each of its four neighbours has a quarter of its top */
static int Ledges(const Cell *cell, const Kind *kind, float flat, int taken, int out)
{
    static const float down[3] = {0, -1, 0};
    int k, q, i;
    for (k = 0; k < 4; k++)
    {
        int c = cell->number % g_across + (k == 3) - (k == 1), r = cell->number / g_across + (k == 2) - (k == 0), axis = k & 1 ? 2 : 0, other = Beyond(cell, k), there = other >= 0 && g_room_of[other] == g_room_of[cell->number];
        int well = c >= 0 && r >= 0 && c < g_across && r < g_down && other < 0 && Well(c, r, g_room_of[cell->number]);
        for (q = 0; q < 4; q++)
        {
            float p[3][3], uv[3][2], low;
            int how = SIDES_OF(cell->number)[4 * k + q], his = there ? SIDES_OF(other)[4 * (k ^ 2) + q] : NO_TOP;
            if (how == NO_TOP || his == how || (how != LEVEL_TOP && (taken || his == LEVEL_TOP)))
                continue;
            for (i = 0; i < 3; i++)
            {
                p[i][axis] = i == 2 ? 0 : q * 150.0f - 300 + i * 150, p[i][2 - axis] = (k < 2 ? -300.0f : 300.0f) * (i == 2 ? 2 : 1);
                p[i][1] = flat + Rise(p[i][0] + cell->place[0], p[i][2] + cell->place[2]);
                uv[i][0] = (p[i][0] + cell->place[0]) / kind->wide, uv[i][1] = (p[i][2] + cell->place[2]) / kind->tall;
            }
            if (well && how == LEVEL_TOP)
            {
                out = Triangle(out, p[0], p[1], p[2], down, (const float(*)[2])uv, 0xFF);
                continue;
            }
            if (how != LEVEL_TOP)
                p[how == DOWN_TOP][1] = cell->low;
            low = there && !OfThings(other) ? g_foot[g_walls[g_wall_first[other]].kind] : Hidden(cell->number, k, q * 5 - 1, q * 5 + 5);
            if (!(low > 100))
                low = cell->low - 25;
            low = min(low, min(p[0][1], p[1][1]) - 5);
            out = Upright(out, cell, kind, k, p[0][axis], p[1][axis], p[0][1], p[1][1], low, 0);
            if (there)
                out = Upright(out, cell, kind, k, p[0][axis], p[1][axis], p[0][1], p[1][1], low, 2);
        }
    }
    return out;
}

/* 1 - a level face of the cell's black that belongs to a piece whose black lies beside it (it is made anew, where it should be) */
static int OfMoved(const Cell *cell, const Point *at)
{
    int i, k, c, n;
    for (i = g_wall_first[cell->number]; i >= 0; i = g_wall_next[i])
    {
        const Band *band = BandOf(&g_walls[i]);
        const float *way = g_walls[i].way;
        if (!band || (band->moved[0] == 0 && band->moved[1] == 0))
            continue;
        n = BlackOf(g_walls[i].model);
        for (k = 0; k + 2 < n; k += 3)
        {
            float off = 0;
            for (c = 0; c < 2; c++)
            {
                const float *p = g_black[k].p, *q = g_black[k + 1].p, *r = g_black[k + 2].p;
                off += fabsf(((p[0] + q[0] + r[0]) * way[c * 2] + (p[2] + q[2] + r[2]) * way[6 + c * 2] - at[0].p[c * 2] - at[1].p[c * 2] - at[2].p[c * 2]) / 3);
            }
            if (off < 2)
                return 1;
        }
    }
    return 0;
}

/* a level face of the middle of a cell. Where the top of a wide room goes on rising two neighbours meet only when they have the same corners along the side between them: long edges there are divided by 150 cm */
static int Middle(int out, const Cell *cell, const Kind *kind, const float *a, const float *b, const float *c)
{
    const float *p[3];
    int i, k;
    p[0] = a, p[1] = b, p[2] = c;
    for (i = 0; i < 3 && g_rise; i++)
        for (k = 0; k < 3; k += 2)
        {
            const float *from = p[i], *to = p[(i + 1) % 3], *other = p[(i + 2) % 3];
            float lo = min(from[2 - k], to[2 - k]), hi = max(from[2 - k], to[2 - k]), at = (ceilf((lo + 2) / 150)) * 150, between[3];
            if (fabsf(fabsf(from[k]) - 300) > 1 || fabsf(from[k] - to[k]) > 1 || at > hi - 2)
                continue;
            /* (the one nearest to its middle) */
            while (at + 150 < hi - 2 && fabsf(at + 150 - (lo + hi) / 2) < fabsf(at - (lo + hi) / 2))
                at += 150;
            between[k] = from[k], between[1] = from[1], between[2 - k] = at;
            return Middle(Middle(out, cell, kind, from, between, other), cell, kind, between, to, other);
        }
    if (out + 3 > VAULT_CORNERS)
        return out;
    g_smooth[out / 3] = 0xFF;
    for (i = 0; i < 3; i++, out++)
    {
        float x = p[i][0] + cell->place[0], z = p[i][2] + cell->place[2];
        g_points[out].p[0] = p[i][0], g_points[out].p[1] = g_rooms[cell->room].flat + Rise(x, z), g_points[out].p[2] = p[i][2];
        g_uv[out][0] = x / kind->wide, g_uv[out][1] = z / kind->tall;
    }
    return out;
}

/* The top of a cell: its middle as high as the others of the room lie, and higher in a wide room. The picture of the stone goes along the wall and up from it, on what is level along the axes of the level */
int VaultShape(const Cell *cell, int bands)
{
    const Room *room = &g_rooms[cell->room];
    const Kind *kind = &Kinds[room->kind];
    int n = CornersOf(cell, g_from, MOST_CORNERS), i, k, c, out = 0, taken = 0, corners = 0;
    float corner[8][2];
    const float *place = cell->place;
    if (bands)
        for (i = g_wall_first[cell->number]; i >= 0; i = g_wall_next[i])
        {
            const Band *band = BandOf(&g_walls[i]);
            taken |= band && band->lines;
            if (band && band->corner && corners < 8)
                corner[corners][0] = -225 * (g_walls[i].way[0] + g_walls[i].way[6]), corner[corners++][1] = -225 * (g_walls[i].way[2] + g_walls[i].way[8]);
        }
    for (i = 0; i + 2 < n; i += 3)
    {
        const float *a = g_from[i].p, *b = g_from[i + 1].p, *d = g_from[i + 2].p;
        float normal[3], length;
        int high = 0;
        Across(a, b, d, normal);
        length = sqrtf(normal[0] * normal[0] + normal[1] * normal[1] + normal[2] * normal[2]);
        if (!(length > 1e-3f))
            continue;
        for (c = 0; c < 3; c++)
            high += g_from[i + c].p[1] > cell->flat - 3;
        if (taken)
        {
            /* (what rises and what lies on the walls is the business of the pieces) */
            if (!(cell->thing || cell->own) || high < 3 || OfMoved(cell, g_from + i))
                continue;
            for (c = 0; c < corners; c++)
            {
                float x = (a[0] + b[0] + d[0]) / 3 - corner[c][0], z = (a[2] + b[2] + d[2]) / 3 - corner[c][1];
                if (fabsf(x) < 74 && fabsf(z) < 74)
                    break;
            }
            if (c < corners)
                continue;
        }
        if (high == 3 && bands)
        {
            out = Middle(out, cell, kind, a, b, d);
            continue;
        }
        if (out + 3 > VAULT_CORNERS)
            break;
        g_smooth[out / 3] = high == 3 ? 0xFF : high ? Sides(normal[0], normal[2]) : ON_WALL;
        for (c = 0; c < 3; c++, out++)
        {
            float x = g_from[i + c].p[0] + place[0], y = g_from[i + c].p[1], z = g_from[i + c].p[2] + place[2];
            g_points[out] = g_from[i + c];
            if (y > cell->flat - 3)
                g_points[out].p[1] = room->flat + Rise(x, z);
            if (fabsf(normal[1]) > 0.97f * length)
                g_uv[out][0] = x / kind->wide, g_uv[out][1] = z / kind->tall;
            else
                g_uv[out][0] = (fabsf(normal[0]) > fabsf(normal[2]) ? z : x) / kind->wide, g_uv[out][1] = -y * 1.28f / kind->tall;
        }
    }
    if (bands && (cell->thing || cell->own) && g_wall_first[cell->number] < 0)
        out = Behind(cell, kind, n, out);
    for (i = taken ? g_wall_first[cell->number] : -1; i >= 0; i = g_wall_next[i])
    {
        const Band *band = BandOf(&g_walls[i]);
        const float *way = g_walls[i].way;
        int whole = !band || !band->lines;
        if (!whole)
        {
            out = Bands(cell, kind, room->flat, &g_walls[i], band, out);
            if ((cell->thing || cell->own) && band->moved[0] == 0 && band->moved[1] == 0)
                continue;
        }
        /* (a piece that is not understood: its own black; one whose black lay beside it: what is level of it) */
        n = BlackOf(g_walls[i].model);
        for (k = 0; k + 2 < n; k += 3)
        {
            float p[3][3], normal[3];
            int high = 0, q;
            for (c = 0; c < 3; c++)
            {
                const float *from = g_black[k + c].p;
                for (q = 0; q < 3; q++)
                    p[c][q] = (from[0] + (whole ? 0 : band->moved[0])) * way[q] + from[1] * way[3 + q] + (from[2] + (whole ? 0 : band->moved[1])) * way[6 + q];
                if (p[c][1] > cell->flat - 3)
                    high++;
            }
            if ((high < 3) != whole)
                continue;
            if (high == 3)
            {
                Across(p[0], p[1], p[2], normal);
                out = Middle(out, cell, kind, p[0], p[normal[1] > 0 ? 2 : 1], p[normal[1] > 0 ? 1 : 2]);
                continue;
            }
            for (c = 0; c < 3; c++)
                if (p[c][1] > cell->flat - 3)
                    p[c][1] = room->flat + Rise(p[c][0] + place[0], p[c][2] + place[2]);
            out = Rising(out, cell, kind, p[0], p[1], p[2], 0);
        }
    }
    if (taken)
        out = Steps(out, cell, kind, room->flat);
    if (bands)
        out = Ledges(cell, kind, room->flat, taken, out);
    for (i = 0; i < g_pillar_count; i++)
        if (g_pillars[i].cell == cell->number)
            out = Head(&g_pillars[i], kind, room->flat, place, out);
    return out;
}

int VaultOuter(const Cell *cell, int corners)
{
    int more = CornersOf(cell, g_from, MOST_CORNERS), i;
    for (i = 0; i + 2 < more && corners + 3 <= VAULT_CORNERS; i += 3, corners += 3)
    {
        memcpy(&g_points[corners], &g_from[i], 3 * sizeof(Point));
        memset(g_uv[corners], 0, 3 * sizeof g_uv[0]);
        g_smooth[corners / 3] = 0;
    }
    for (i = 0; i + 2 < corners; i += 3)
    {
        Point second = g_points[i + 1];
        g_points[i + 1] = g_points[i + 2], g_points[i + 2] = second;
    }
    return corners;
}

/* ------------------------------------------------------------------ a level */

void VaultEnd(void)
{
    g_open = NULL;
    free(g_covered), g_covered = NULL;
    free(g_rise), g_rise = NULL;
    free(g_hill), g_hill = NULL;
    free(g_pillars), g_pillars = NULL;
    free(g_wall_first), g_wall_first = NULL;
    free(g_wall_next), g_wall_next = NULL;
    free(g_bands), g_bands = NULL;
    free(g_stones), g_stones = NULL;
    free(g_squares), g_squares = NULL;
    free(g_posts), g_posts = NULL;
    free(g_edges), g_edges = NULL;
    free(g_crests), g_crests = NULL;
    free(g_rock), g_rock = NULL;
    free(g_sides), g_sides = NULL;
    free(g_joints), g_joints = NULL;
    free(g_joint_first), g_joint_first = NULL;
}

int VaultBegin(const Cell *cells, int count, const Room *rooms, const DWORD *room_of, int across, int down, const Wall *walls, int wall_count)
{
    int i;
    VaultEnd();
    g_cells = cells, g_count = count, g_rooms = rooms, g_room_of = room_of, g_across = across, g_down = down, g_walls = walls, g_wall_count = wall_count;
    g_pillar_count = g_band_count = g_band_lines = g_band_none = g_rocks_known = 0;
    g_pillars = (Pillar *)malloc(MOST_PILLARS * sizeof(Pillar));
    g_wall_first = (int *)malloc((size_t)across * down * sizeof(int));
    g_wall_next = (int *)malloc((size_t)max(1, wall_count) * sizeof(int));
    g_bands = (Band *)malloc(MOST_BANDS * sizeof(Band));
    g_stones = (Point *)malloc(WALL_CORNERS * sizeof(Point));
    g_squares = (float *)malloc(SQUARES * SQUARES * sizeof(float));
    g_posts = (Post *)malloc(MOST_POSTS * sizeof(Post));
    g_edges = (Edge *)malloc(MOST_EDGES * sizeof(Edge));
    g_crests = (float *)calloc((size_t)across * down * 4 * CREST, sizeof(float));
    g_rock = (Point *)malloc(ROCK_CORNERS * sizeof(Point));
    g_sides = (BYTE *)calloc((size_t)across * down, 16);
    if (!g_pillars || !g_wall_first || !g_wall_next || !g_bands || !g_stones || !g_squares || !g_posts || !g_edges || !g_crests || !g_rock || !g_sides)
    {
        VaultEnd();
        return 0;
    }
    for (i = 0; i < across * down; i++)
        g_wall_first[i] = -1;
    for (i = 0; i < wall_count; i++)
        g_wall_next[i] = g_wall_first[walls[i].cell], g_wall_first[walls[i].cell] = i;
    if (!Lows())
    {
        VaultEnd();
        return 0;
    }
    Fronts();
    Joints();
    return 1;
}

/* for the kit's own check: the top of a piece in words, the first time it is asked for */
void VaultSay(const Wall *wall)
{
    int line, i;
    Band *band = (Band *)BandOf(wall);
    if (!band || band->said)
        return;
    band->said = 1;
    printf("%-14s", wall->name);
    for (line = 0; line < band->lines; line++)
    {
        for (i = 0; i < band->count[line]; i++)
        {
            const Stop *s = &band->at[band->first[line] + i];
            printf("%s(%.0f,%.0f y%.0f b%.0f,%.0f)", i ? " " : " | ", s->x, s->z + 300, s->y, s->back_x, s->back_z + 300);
        }
        printf(" up");
        for (i = 0; i < band->high_count[line]; i++)
            printf(" (%.0f,%.0f)", band->high[band->high_first[line] + i][0], band->high[band->high_first[line] + i][1] + 300);
    }
    printf("\n");
}

const char *VaultTold(void)
{
    static char text[300];
    int k, n = 0;
    n = _snprintf_s(text, sizeof text, _TRUNCATE, "pieces=%d bands=%d plain=%d steps=%d", g_band_count, g_band_lines, g_band_none, g_steps);
    for (k = 0; k < KINDS && n > 0 && n < 260; k++)
        if (g_front[k] > 0)
            n += _snprintf_s(text + n, sizeof text - n, _TRUNCATE, " %s=%.0f/%.0f", Kinds[k].set, g_front[k], g_foot[k]);
    return text;
}
