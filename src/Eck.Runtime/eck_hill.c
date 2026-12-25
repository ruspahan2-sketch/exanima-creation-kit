/*
 * A hill over a cellar: its light, and the map people walk by (0.9.79, the user's point 89: «В каких то местах прям застреваю в воздухе»).
 *
 * The game lets nobody take a step its map has no room for: columns of 30 cm in steps of 10 cm, filled by the ground, by the floors and by the clouds of points of whatever stands in the level (FUN_1000CA450,
 * research/evidence/walk_height_report.md). The cloud of a wall has the black in it that lies on every wall of the game: up to 4.5 m, a metre and a half to both sides. Under the ground nobody comes so high.
 * On the hill over the crypt of the island each of its walls was a wall for whoever walked up there: the player stood still in the middle of a meadow, his feet at 3.2 m (SEEN: 270..460 all along the border).
 * And the turf itself was not on the map at all: nobody but the player would go there.
 *
 * So, before the game makes floors of the filled steps (FUN_1000C8AC0), over the cellar and round it all that is higher than its walls goes, and the turf comes in. A column has room for two floors: that of the
 * room below and the hill. What hangs or stands in between - a chandelier, the top of an arch - becomes a part of the hill's.
 *
 * The same black stops the scattered light, as every cloud of points does (FUN_1001f4f30 puts them into the volume of the light, one node after another): along each wall of the crypt a dark band lay on the turf,
 * and in it whoever stood there (SEEN by colours: nothing at all of the light of the sky there, all of it a step away). There the walls give only what of them is lower than the ceiling, and the turf has a cloud
 * of its own (HillMaker.cs): the light lies on it as on the land, and below it the crypt is as dark as it was.
 */
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <math.h>
#include <stdlib.h>
#include <string.h>
#include "eck_game.h"
#include "eck_open.h"
#include "eck_vault.h"
#include "eck_ceiling.h"
#include "eck_hill.h"

/* of the map: its columns across and down, a column's breadth, how high step 0 lies, the filled steps: 32 bytes for a column */
#define ACROSS 0x10
#define DOWN 0x14
#define BREADTH 0x18
#define BASE 0x30
#define FILLED 0x38
#define STEPS 256
#define APART 12                /* steps with no more than these between them are one floor */

static const Site Places[] = {
    {"MapFloors", 0xCAEA9, 24, "E8 12 DC FF FF 90 66 0F 6F B4 24 90 00 00 00 66 44 0F 6F 84 24 A0 00 00"},
    {"Floors", 0xC8AC0, 24, "53 57 56 41 54 41 55 41 56 41 57 48 8D 64 24 C0 48 89 4C 24 20 48 89 C8"},
};

#define BLACK 165.0f            /* so far beside a wall its black reaches */
#define NO_TURF -1e9f

static int Filled(const BYTE *column, int step) { return column[step >> 3] >> (step & 7) & 1; }
static void Clear(BYTE *column, int from) { int k; for (k = max(0, from); k < STEPS; k++) column[k >> 3] &= ~(1 << (k & 7)); }
static void Fill(BYTE *column, int from, int to) { int k; for (k = max(0, from); k <= to && k < STEPS; k++) column[k >> 3] |= 1 << (k & 7); }

/* the floors of a column from above, as the game counts them: their lowest steps */
static int Floors(const BYTE *column, int *lowest, int most)
{
    int n = 0, k, empty = APART + 1;
    for (k = STEPS - 1; k >= 0; k--)
        if (Filled(column, k))
        {
            if (empty > APART && n == most)
                return n + 1;
            if (empty > APART)
                n++;
            lowest[n - 1] = k, empty = 0;
        }
        else
            empty++;
    return n;
}

static void Raise(BYTE *map)
{
    int across = (int)U32AT(map, ACROSS), down = (int)U32AT(map, DOWN), corners = 0, i, k, x, z, x0, z0, x1, z1, n, wide, changed = 0;
    float breadth = F32AT(map, BREADTH), base = F32AT(map, BASE), box[4], over = OpenHill(box), *turf;
    short (*cells)[2];
    const BYTE *hill = OpenHillNode(&cells, &n);
    BYTE *filled = PTRAT(map, FILLED);
    Point *points = hill && over > 0 && filled && across > 0 && down > 0 && breadth > 1 ? CeilingPoints(hill, &corners) : NULL;
    if (!points || corners < 3)
    {
        free(points);
        return;
    }
    x0 = max(1, (int)floorf((box[0] - 600) / breadth) + across / 2), z0 = max(1, (int)floorf((box[1] - 600) / breadth) + down / 2);
    x1 = min(across - 2, (int)floorf((box[2] + 600) / breadth) + across / 2), z1 = min(down - 2, (int)floorf((box[3] + 600) / breadth) + down / 2);
    wide = x1 - x0 + 1;
    turf = x1 > x0 && z1 > z0 ? (float *)malloc((size_t)wide * (z1 - z0 + 1) * sizeof(float)) : NULL;
    for (i = 0; turf && i < wide * (z1 - z0 + 1); i++)
        turf[i] = NO_TURF;
    /* how high the turf lies in the middle of every column */
    for (i = 0; turf && i + 2 < corners; i += 3)
    {
        const float *a = points[i].p, *b = points[i + 1].p, *c = points[i + 2].p;
        float area = (b[0] - a[0]) * (c[2] - a[2]) - (c[0] - a[0]) * (b[2] - a[2]);
        if (fabsf(area) < 1 || min(a[1], min(b[1], c[1])) < 0)
            continue;
        for (z = max(z0, (int)floorf(min(a[2], min(b[2], c[2])) / breadth) + down / 2); z <= z1 && (z - down / 2) * breadth <= max(a[2], max(b[2], c[2])); z++)
            for (x = max(x0, (int)floorf(min(a[0], min(b[0], c[0])) / breadth) + across / 2); x <= x1 && (x - across / 2) * breadth <= max(a[0], max(b[0], c[0])); x++)
            {
                float px = (x - across / 2 + 0.5f) * breadth - a[0], pz = (z - down / 2 + 0.5f) * breadth - a[2];
                float u = (px * (c[2] - a[2]) - (c[0] - a[0]) * pz) / area, v = ((b[0] - a[0]) * pz - px * (b[2] - a[2])) / area, y = a[1] + (b[1] - a[1]) * u + (c[1] - a[1]) * v;
                float *to = &turf[(z - z0) * wide + x - x0];
                if (u >= -1e-3f && v >= -1e-3f && u + v <= 1.001f && y > *to)
                    *to = y;
            }
    }
    for (z = z0; turf && z <= z1; z++)
        for (x = x0; x <= x1; x++)
        {
            float px = (x - across / 2 + 0.5f) * breadth, pz = (z - down / 2 + 0.5f) * breadth, away = 1e9f, high = turf[(z - z0) * wide + x - x0];
            BYTE *column = filled + ((size_t)z * across + x) * 32;
            int top = (int)floorf((high - base) / 10 + 0.5f), lowest[3];
            for (k = 0; k < n && away > 0; k++)
            {
                float cx = (cells[k][0] - OpenHalf(0)) * 600.0f, cz = (cells[k][1] - OpenHalf(1)) * 600.0f, dx = max(max(cx - px, px - cx - 600), 0), dz = max(max(cz - pz, pz - cz - 600), 0);
                away = min(away, max(dx, dz));
            }
            if (away > BLACK && high == NO_TURF)
                continue;
            if (away <= BLACK)
                /* (within, what is higher than the ceiling; beside the walls all that is higher than the turf, or than the wall where there is none) */
                Clear(column, away <= 0 ? (int)((over + 3 - base) / 10) : high != NO_TURF ? top : (int)((over - 20 - base) / 10));
            if (high != NO_TURF && top > 1)
            {
                Fill(column, top - 2, top - 1);
                while (Floors(column, lowest, 2) > 2)
                    Fill(column, lowest[1], lowest[0]);
            }
            changed++;
        }
    Log("hill on the map columns=%d cells=%d", changed, n);
    free(turf);
    free(points);
}

/* a node: its marks (0x10 - it moves), its name, the points of its cloud: how many, where they are */
#define FLAGS 0x0C
#define NAME 0x140
#define POINTS 0x358
#define POINT_LIST 0x360
#define NODE_HEAD 0x380
typedef void (*CloudFn)(BYTE *volume, BYTE *node, const float *way, float much);
static volatile CloudFn g_cloud;

/* way - three rows and the place of the node in the level. (In a thread of the light's) */
static void Cloud(BYTE *volume, BYTE *node, const float *way, float much)
{
    int n, i, k = 0;
    float over;
    while (!g_cloud)
        Sleep(0);
    if (node[NAME] == '+' && !(U32AT(node, FLAGS) & 0x10) && (n = (int)U32AT(node, POINTS)) > 0 && PTRAT(node, POINT_LIST) && (over = OpenBeside(way + 9)) > 0)
    {
        BYTE like[NODE_HEAD];
        const float *p = (const float *)PTRAT(node, POINT_LIST);
        float *own = (float *)malloc((size_t)n * 12);
        if (own)
        {
            for (i = 0; i < n; i++, p += 3)
                if (p[0] * way[1] + p[1] * way[4] + p[2] * way[7] + way[10] <= over + 3)
                    memcpy(own + 3 * k++, p, 12);
            memcpy(like, node, sizeof like);
            U32AT(like, POINTS) = k;
            PTRAT(like, POINT_LIST) = (BYTE *)own;
            g_cloud(volume, like, way, much);
            free(own);
            return;
        }
    }
    g_cloud(volume, node, way, much);
}

static void MapFloors(BYTE *map)
{
    __try
    {
        Raise(map);
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("hill fault");
    }
    ((void (*)(BYTE *))GAME(0xC8AC0))(map);
}

void HillStart(BYTE *image)
{
    static const Site Light[] = {{"CloudInVolume", 0x1F4F30, 24, "55 48 89 E5 48 8D A4 24 10 FF FF FF 48 89 9D 48 FF FF FF 48 89 4D E0 48"}};
    int map = PlacesRight(image, Places, sizeof Places / sizeof Places[0], "hill") && Lead(0xCAEA9, 0xC8AC0, (void *)MapFloors);
    if (PlacesRight(image, Light, 1, "hill"))
        g_cloud = (CloudFn)Detour(0x1F4F30, 12, (void *)Cloud);
    Log("hill on map=%d light=%d", map, g_cloud != NULL);
}
