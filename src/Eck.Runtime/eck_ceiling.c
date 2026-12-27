/*
 * Ceilings of the rooms, in the views from behind and out of the eyes (the user's point 75, its second half).
 *
 * The game looks at a level from above, so its rooms have no tops: over the walls there is black, and from a raised place, or with the camera near the top of a wall, other rooms are seen over it.
 * Yet each cell of a level has the shape of its top: black pieces of the wall's set that lie on the wall and rise from it to 4 m and more in the middle of the room, round the arches too
 * (FUN_100145C90 puts them together to «+Ceiling», FUN_100142900 makes the black covers over the rooms of them). From each of them a mesh of the same shape is made here when the level has been put
 * together, of the stone of its walls, by the same functions of the game that make the floor of a cell. So lamps, the torch in his hand, their shadows, the haze, the scattered light, what stands before what
 * are the game's own, and what lies behind the ceilings is not drawn (eck_hide.c). Which shape it has - it springs from a band of stone over the walls - is reckoned in eck_vault.c.
 *
 * A level under the open sky (eck_open.c) has no black and gets no tops; but what lies under the ground there, the crypt of the island, is a dungeon like any other. The kit has put a flat lid over it, for the sun and
 * for the dark (RoofMaker.cs, a node «Lid…»). The rooms under a lid get tops as well, of the black the pieces of their walls still have, and in the views along the ground these stand in the lid's place.
 *
 * In the game's own view, from above, they are left out (CeilingOut, asked by eck_hide.c), so nothing is made when that part is not there.
 *
 * And not all that has black over it is a room: the gardens, the yards and the streets of four levels lie under the open sky (the user's point 110: a roof where none is meant is to go, only what lies under
 * the ground has one). No level says so; what its authors have laid on the ground does (Sky, below). The ground is read after the walls: only then the tops are made. From such a yard one looks at the houses beside it
 * from outside, over their walls: there the tops have a second side, black as the night over them - without it the inner side of the far half of a vault was seen, in the light of the room.
 */
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <math.h>
#include <stdlib.h>
#include <string.h>
#include "eck_game.h"
#include "eck_camera.h"
#include "eck_open.h"
#include "eck_hide.h"
#include "eck_vault.h"
#include "eck_ceiling.h"

/* the call within the function that puts a level together (FUN_100148790) that gives its floors and walls to the rooms (FUN_100148280), the last thing it does */
#define ROOMS_CALL 0x148AFF
/* the call within the reading of a level (FUN_10017fea0) that reads its ground (FUN_10017fdc0), after the level has been put together; it tells whether there is any */
#define GROUND_CALL 0x18002B
/* the call within the drawing of one piece (FUN_1001ffba0) that finds its place in the volume of the scattered light */
#define VOLUME_CALL 0x20005A

static const Site Places[] = {
    {"CallToRooms", 0x148AFF, 24, "E8 7C F7 FF FF EB 38 4C 8D 05 D3 56 1B 00 48 8B 45 F0 48 8B 10 48 8B 4D"},
    {"ToRooms", 0x148280, 24, "53 57 56 41 54 41 55 41 56 41 57 48 8D 64 24 D0 49 89 CF 48 89 54 24 28"},
    {"NewMesh", 0x5C990, 24, "55 48 89 E5 48 8D 64 24 C0 48 89 4D F0 48 89 55 F8 48 83 FA 01 75 15 48"},
    {"AddMesh", 0x645E0, 24, "53 57 56 41 54 41 55 41 56 41 57 48 8D A4 24 30 FF FF FF 48 89 8C 24 A0"},
    {"PiecesInTurn", 0x64250, 24, "53 57 56 41 54 41 55 48 8D 64 24 B0 48 89 CB 48 83 BB F0 02 00 00 00 0F"},
    {"PointsOnce", 0x67070, 24, "53 57 56 41 54 41 55 41 56 48 8D 64 24 C8 48 89 CB 40 88 D6 48 C7 44 24"},
    {"Corners", 0x68730, 24, "55 48 89 E5 48 8D A4 24 50 FF FF FF 48 89 5D 80 48 89 75 88 48 89 4D F8"},
    {"InWorld", 0x50EB0, 24, "55 48 89 E5 48 8D 64 24 90 48 89 5D C8 48 89 7D D0 48 89 75 D8 48 89 4D"},
    {"BoxRound", 0x5D160, 24, "53 56 48 8D 64 24 D8 48 89 CB 48 83 BB B0 02 00 00 00 74 09 48 8B B3 B0"},
    {"Longer", 0xEE10, 24, "48 8D 64 24 D8 FF 15 1D C7 29 00 90 48 8D 64 24 28 C3 00 00 00 00 00 00"},
    {"MaterialOf", 0x6E370, 24, "55 48 89 E5 48 8D A4 24 40 FF FF FF 48 89 4D E8 48 89 55 F8 44 89 45 F0"},
    {"CallVolume", 0x20005A, 24, "E8 21 3C FF FF 48 8B 44 24 2C 48 89 44 24 20 8B 44 24 34 89 44 24 28 4C"},
    {"CallGround", 0x18002B, 24, "E8 90 FD FF FF 84 C0 75 24 48 83 3D D4 32 37 00 00 74 1A 48 8B 0D CB 32"},
    {"ReadGround", 0x17FDC0, 24, "53 56 48 8D 64 24 B8 30 DB 48 8B 01 48 89 44 24 20 48 8B 41 08 48 89 44"},
    {"InVolume", 0x1F3C80, 24, "53 57 56 41 54 41 55 48 8D 64 24 E0 48 89 CB 48 89 D6 4C 89 C7 45 88 CC"},
};

typedef BYTE *(*BuilderFn)(BYTE *level);
typedef void (*ToRoomsFn)(BYTE *rooms, BYTE **things, int count);
typedef BYTE *(*NewFn)(void *kind, __int64 make);
typedef void (*AddFn)(BYTE *to, BYTE *mesh);
typedef void (*MeshFn)(BYTE *mesh);
typedef void (*MeshHowFn)(BYTE *mesh, char how);
typedef void (*LongerFn)(void *at, __int64 size);
typedef BYTE *(*MaterialFn)(BYTE *library, const char *name, int how);
#define MESH_KIND 0x2FF1F8

/* of a mesh: its place, name, pieces (the last one, the list; of a piece: the last triangle, the material), triangles (the last one), lists of corners, streams of numbers */
#define KIND_FLAGS 0x08
#define FLAGS 0x0C
#define MIDDLE_THERE 0x20
#define PLACE 0x94
#define NAME 0x140
#define LAST_PIECE 0x1C8
#define PIECES 0x1D0
#define PIECE_LAST 0xB4
#define PIECE_MATERIAL 0xD0
#define LAST_TRIANGLE 0x268
#define LAST_LIST 0x26C
#define LISTS 0x270
#define LAST_STREAM 0x278
#define STREAMS 0x280
#define CORNERS 0x290
#define EDGES 0x298
#define SMOOTH 0x2A0
#define PIECE_OF 0x2F0
/* of a material */
#define MATERIAL_NAME 0x208
#define USED 0x218

#define CASTS 0x10000
#define LIT 0x20000

/* of a level and of the graph of its rooms (eck_open.c) */
#define LEVEL_ACROSS 0x2E8
#define LEVEL_DOWN 0x2EC
#define LEVEL_WALLS 0x2D8
#define BUILT 0x80000            /* of a cell's walls: it is one of the level's */
#define LEVEL_SETS 0x2F8
#define WITH_BLACK 0xAE8        /* of the builder: its two lowest bits */
#define KIND_OF_CELL 0x1F0000   /* of its sets: the kind of the cell's special piece */
#define NO_CEILING 0x10000
#define LEVEL_SCENE 0x220
#define LEVEL_ROOMS 0x320
#define ROOMS_LEVEL 0x08
#define LIBRARY 0x3B8

static const char Ours[16] = "+Ceiling eck", Outer[16] = "+Ceiling out";
static volatile LONG g_ready;           /* 1 - the levels lead here, 2 - and the game's own view leaves the tops out: they can be made; -1 - they cannot */
static volatile LONG g_on = 1;          /* (a test turns it by hand: its place is in the log) */
static int g_triangles;
static volatile LONG g_bands = 1;       /* (0 - as it was till 0.9.77, for a comparison) */

/* the stones the tops are made of (Kinds, eck_vault.c), as far as the level has them */
static BYTE *g_stones[KINDS];
static char g_asked[KINDS];

static BYTE *StoneOf(BYTE *library, int kind)
{
    int i;
    if (!g_asked[kind])
        for (i = 0, g_asked[kind] = 1; i < 3 && Kinds[kind].stones[i] && !g_stones[kind]; i++)
        {
            char name[17] = "";
            BYTE *stone;
            strcpy_s(name, sizeof name, Kinds[kind].stones[i]);
            stone = ((MaterialFn)GAME(0x6E370))(library, name, 0);      /* (one that is not there is told by another name) */
            if (stone && !_strnicmp((const char *)stone + MATERIAL_NAME, name, 16))
                g_stones[kind] = stone;
            Log("ceiling walls=%s stone=%s there=%d", Kinds[kind].set, name, g_stones[kind] != NULL);
        }
    return g_stones[kind];
}

/* ------------------------------------------------------------------ what the shape is made from */

/* the points of a mesh of the game's, corner by corner */
static int PointsOf(const BYTE *mesh, Point *to, int most)
{
    int count = (int)U32AT(mesh, LAST_TRIANGLE) + 1, streams = (int)U32AT(mesh, LAST_STREAM) + 1, i, corner;
    BYTE *stream = PTRAT(mesh, STREAMS);
    const DWORD *corners = (const DWORD *)PTRAT(mesh, CORNERS), *list;
    for (i = 0; stream && i < streams && (U32AT(stream, 4) & 0xFFFF) != 1; i++)
        stream += 0x18;
    if (!stream || i >= streams || count < 1 || count * 3 > most || U32AT(stream, 8) > U32AT(mesh, LAST_LIST))
        return 0;
    list = (const DWORD *)PTRAT(PTRAT(mesh, LISTS), U32AT(stream, 8) * 0x10 + 8);
    for (i = 0; i < count * 3; i++)
    {
        corner = corners ? (int)corners[i] : i;
        if (list[corner] >= U32AT(stream, 0x0C))
            return 0;
        memcpy(&to[i], PTRAT(stream, 0x10) + list[corner] * 12, 12);
    }
    return count * 3;
}

/* of a mesh what hangs on it: how many, less one, their list; its place among its parent's axes: three rows and the point */
#define HANGS 0x118
#define HANG_LIST 0x120
#define MODEL 0x138
#define WAY 0x70

int VaultBlack(const Cell *cell, Point *to, int most) { return PointsOf((const BYTE *)cell->thing, to, most); }

/* The pieces of the walls that stand in a level are copies of those of their set, and have only a place of their own; the shape lies in the set, with its black («+R…») beside it, which the builder of the level has
 * put into «+Ceiling» (two pieces have it by another name, «+W…», and there it stays with them). An arch, a door's frame hang on the piece */
static int Hanging(const BYTE *of, int black, Point *to, int most, int depth)
{
    int n = (int)U32AT(of, HANGS), i, k, have = 0;
    for (i = 0; PTRAT(of, HANG_LIST) && i <= n && i < 64 && depth < 4; i++)
    {
        const BYTE *mesh = PTRAT(PTRAT(of, HANG_LIST), i * 8), *shape;
        const float *way;
        const char *name;
        int got, first = have;
        /* (the flame of a torch hangs there, too: it is no mesh) */
        if (!mesh || (U32AT(mesh, KIND_FLAGS) & 0x89) != 0x89)
            continue;
        name = (const char *)mesh + NAME;
        if (black ? name[0] != '+' || (name[1] != 'R' && name[1] != 'W') : name[0] == '+' || name[0] == '[' || name[0] == '#' || name[0] == '%')
            continue;
        shape = PTRAT(mesh, MODEL) ? PTRAT(mesh, MODEL) : mesh;
        way = (const float *)(mesh + WAY);
        got = PointsOf(shape, to + have, most - have);
        have += got;
        if (!black)
            have += Hanging(shape, 0, to + have, most - have, depth + 1);
        for (k = first; k < have; k++)
        {
            float p[3];
            memcpy(p, to[k].p, 12);
            to[k].p[0] = p[0] * way[0] + p[1] * way[3] + p[2] * way[6] + way[9];
            to[k].p[1] = p[0] * way[1] + p[1] * way[4] + p[2] * way[7] + way[10];
            to[k].p[2] = p[0] * way[2] + p[1] * way[5] + p[2] * way[8] + way[11];
        }
    }
    return have;
}

int VaultModel(const void *model, int what, Point *to, int most)
{
    int n = what == VAULT_BLACK ? 0 : PointsOf((const BYTE *)model, to, most);
    return what == VAULT_ALONE ? n : n + Hanging((const BYTE *)model, what == VAULT_BLACK, to + n, most - n, 0);
}

/* all things of a part of the level: the tops may stand on them */
static void Bearing(const BYTE *thing, int depth)
{
    const BYTE *model = PTRAT(thing, MODEL) ? PTRAT(thing, MODEL) : thing;      /* (one of many alike: the first of them has the mesh and its box) */
    const char *name = (const char *)thing + NAME;
    int i, n = (int)U32AT(thing, HANGS);
    if ((U32AT(thing, KIND_FLAGS) & 0xFFF) == 0x89 && name[0] != '+' && name[0] != '[')
        VaultBears(name, model, (const float *)(model + 0x10), (const float *)(model + 0x30), (const float *)(thing + WAY));
    for (i = 0; depth < 4 && PTRAT(thing, HANG_LIST) && i <= n && i < 65536; i++)
        if (PTRAT(PTRAT(thing, HANG_LIST), i * 8))
            Bearing(PTRAT(PTRAT(thing, HANG_LIST), i * 8), depth + 1);
}

/* the corners of a node of the level's, where they are in it; the caller frees them */
Point *CeilingPoints(const BYTE *node, int *corners)
{
    const BYTE *shape = PTRAT(node, MODEL) ? PTRAT(node, MODEL) : node;
    const float *way = (const float *)(node + WAY);
    int most = 3 * min((int)U32AT(shape, LAST_TRIANGLE) + 1, 200000), i, k;
    Point *points = most > 0 ? (Point *)malloc(most * sizeof(Point)) : NULL;
    *corners = points ? PointsOf(shape, points, most) : 0;
    for (i = 0; i < *corners; i++)
    {
        float p[3];
        memcpy(p, points[i].p, 12);
        for (k = 0; k < 3; k++)
            points[i].p[k] = p[0] * way[k] + p[1] * way[3 + k] + p[2] * way[6 + k] + way[9 + k];
    }
    return points;
}

/* the lids of the kit's over what lies under the ground, among the things that hang on a room or on the level itself; under - which cells of the level lie below one */
#define MOST_LIDS 8
static const BYTE *g_lids[MOST_LIDS];
static volatile LONG g_lid_count;

static void Lids(const BYTE *on, BYTE *under, int across, int down)
{
    int n = on ? (int)U32AT(on, HANGS) : -1, i, k, corners, column, row;
    for (i = 0; n < 100000 && i <= n && on && PTRAT(on, HANG_LIST) && g_lid_count < MOST_LIDS; i++)
    {
        const BYTE *lid = PTRAT(PTRAT(on, HANG_LIST), i * 8);
        Point *points;
        if (!lid || memcmp(lid + NAME, "Lid", 3) || lid[NAME + 3] < '0' || lid[NAME + 3] > '9')
            continue;
        points = CeilingPoints(lid, &corners);
        for (k = 0; k + 2 < corners; k += 3)
        {
            const float *a = points[k].p, *b = points[k + 1].p, *c = points[k + 2].p;
            float area = (b[0] - a[0]) * (c[2] - a[2]) - (c[0] - a[0]) * (b[2] - a[2]);
            /* (its level faces over the rooms: two to a cell. What lies lower is under its eaves) */
            if (fabsf(area) < 100 || fabsf(a[1] - b[1]) + fabsf(a[1] - c[1]) > 1 || a[1] < 250)
                continue;
            for (row = max(0, (int)floorf(min(a[2], min(b[2], c[2])) / 600) + down / 2); row < down && (row - down / 2) * 600 < max(a[2], max(b[2], c[2])); row++)
                for (column = max(0, (int)floorf(min(a[0], min(b[0], c[0])) / 600) + across / 2); column < across && (column - across / 2) * 600 < max(a[0], max(b[0], c[0])); column++)
                {
                    float x = (column - across / 2) * 600.0f + 303 - a[0], z = (row - down / 2) * 600.0f + 307 - a[2], u = (x * (c[2] - a[2]) - (c[0] - a[0]) * z) / area, v = ((b[0] - a[0]) * z - x * (b[2] - a[2])) / area;
                    if (u >= 0 && v >= 0 && u + v <= 1)
                        under[row * across + column] = 1;
                }
        }
        if (corners)
            g_lids[g_lid_count++] = lid;
        free(points);
    }
}

/* the hills over them («Roof…» of the same number) */
static void Hills(const BYTE *on)
{
    int n = on ? (int)U32AT(on, HANGS) : -1, i, k, corners;
    for (i = 0; n < 100000 && i <= n && on && PTRAT(on, HANG_LIST); i++)
    {
        const BYTE *roof = PTRAT(PTRAT(on, HANG_LIST), i * 8);
        Point *points;
        for (k = 0; roof && !memcmp(roof + NAME, "Roof", 4) && k < g_lid_count; k++)
            if (!strncmp((const char *)roof + NAME + 4, (const char *)g_lids[k] + NAME + 3, 12))
            {
                points = CeilingPoints(roof, &corners);
                VaultHill(points, corners);
                free(points);
            }
    }
}

/* a piece of black that hangs on a wall's model: a top begins as its copy where the game has put none together */
static BYTE *BlackOn(const BYTE *model)
{
    int n = (int)U32AT(model, HANGS), i;
    for (i = 0; PTRAT(model, HANG_LIST) && i <= n && i < 64; i++)
    {
        BYTE *mesh = PTRAT(PTRAT(model, HANG_LIST), i * 8);
        if (mesh && (U32AT(mesh, KIND_FLAGS) & 0x89) == 0x89 && mesh[NAME] == '+' && mesh[NAME + 1] == 'R')
            return PTRAT(mesh, MODEL) ? PTRAT(mesh, MODEL) : mesh;
    }
    return NULL;
}

/* which of the different ones each of these is, by their order; how many there are */
static int Once(const float *of, int wide, int n, int *which)
{
    static int first[16384], next[VAULT_CORNERS], at[VAULT_CORNERS];
    int i, k, many = 0, size = 256;
    while (size < n && size < 16384)
        size *= 2;
    memset(first, -1, size * sizeof(int));
    for (i = 0; i < n; i++)
    {
        const DWORD *bits = (const DWORD *)(of + (size_t)i * wide);
        DWORD hash = 0;
        for (k = 0; k < wide; k++)
            hash = (hash ^ bits[k]) * 0x9E3779B1u, hash ^= hash >> 15;
        hash &= size - 1;
        for (k = first[hash]; k >= 0 && memcmp(of + (size_t)at[k] * wide, bits, wide * sizeof(float)); k = next[k])
            ;
        if (k < 0)
            k = many++, at[k] = i, next[k] = first[hash], first[hash] = k;
        which[i] = k;
    }
    return many;
}

/* a mesh of the scene of these points; it begins as a copy of the black one, so that the game makes all its lists. Without a stone it stays black: the other side of a top */
static BYTE *Make(BYTE *black, const float *place, BYTE *stone, int n)
{
    BYTE *mesh = ((NewFn)GAME(0x5C990))(GAME(MESH_KIND), 1), *piece, *stream;
    LongerFn longer = (LongerFn)GAME(0xEE10);
    int i, k, streams, lists, triangles = n / 3;
    static int which[2][VAULT_CORNERS];
    int many[2], of_list[2] = {-1, -1};
    if (!mesh)
        return NULL;
    memcpy(mesh + NAME, stone ? Ours : Outer, 16);
    memcpy(mesh + PLACE, place, 12);
    U32AT(mesh, KIND_FLAGS) |= 0x1000;
    U32AT(mesh, FLAGS) = (U32AT(mesh, FLAGS) & ~CASTS) | LIT | 0x1000;
    ((AddFn)GAME(0x645E0))(mesh, black);
    streams = (int)U32AT(mesh, LAST_STREAM) + 1;
    lists = (int)U32AT(mesh, LAST_LIST) + 1;
    piece = PTRAT(PTRAT(mesh, PIECES), 0);
    if (U32AT(mesh, LAST_PIECE) != 0 || !piece || streams < 2 || lists < 2)
        return NULL;
    if (stone)
    {
        U32AT(PTRAT(piece, PIECE_MATERIAL), USED)--;
        PTRAT(piece, PIECE_MATERIAL) = stone;
        U32AT(stone, USED)++;
    }
    U32AT(piece, PIECE_LAST) = triangles - 1;
    U32AT(mesh, LAST_TRIANGLE) = triangles - 1;
    /* (each place once: the game's function that looks for equal ones compares every one with every other) */
    many[0] = Once((const float *)VaultPoints, 3, n, which[0]), many[1] = Once((const float *)VaultUv, 2, n, which[1]);
    for (i = 0, stream = PTRAT(mesh, STREAMS); i < streams; i++, stream += 0x18)
    {
        DWORD kind = U32AT(stream, 4) & 0xFFFF;
        if (kind == 1 || (kind == 0x10 && (U32AT(stream, 4) & 0xFF0000) == 0xF20000))
            of_list[kind != 1] = (int)U32AT(stream, 8);
    }
    for (i = 0, stream = PTRAT(mesh, STREAMS); i < streams; i++, stream += 0x18)
    {
        DWORD kind = U32AT(stream, 4) & 0xFFFF, size = (U32AT(stream, 4) & 0xFF0000) == 0xF30000 ? 12 : (U32AT(stream, 4) & 0xFF0000) == 0xF20000 ? 8 : (U32AT(stream, 4) & 0xFF0000) == 0xB40000 ? 4 : 32;
        int list = (int)U32AT(stream, 8), have = list == of_list[0] ? many[0] : list == of_list[1] ? many[1] : n;
        longer(stream + 0x10, (__int64)have * size);
        U32AT(stream, 0x0C) = have;
        if ((kind == 1 && list == of_list[0]) || (kind == 0x10 && size == 8 && list == of_list[1]))
            for (k = 0; k < n; k++)
                memcpy(PTRAT(stream, 0x10) + which[kind != 1][k] * size, kind == 1 ? (const void *)&VaultPoints[k] : (const void *)VaultUv[k], size);
        else
            memset(PTRAT(stream, 0x10), size == 4 ? 0xFF : 0, (size_t)have * size);
    }
    for (i = 0; i < lists; i++)
    {
        BYTE *list = PTRAT(mesh, LISTS) + i * 0x10;
        longer(list + 8, (__int64)n * 4);
        for (k = 0; k < n; k++)
            ((int *)PTRAT(list, 8))[k] = i == of_list[0] ? which[0][k] : i == of_list[1] ? which[1][k] : k;
    }
    longer(mesh + PIECE_OF, (__int64)triangles * 4);
    memset(PTRAT(mesh, PIECE_OF), 0, (size_t)triangles * 4);
    if (PTRAT(mesh, SMOOTH))
        longer(mesh + SMOOTH, (__int64)triangles * 4);
    for (k = 0; PTRAT(mesh, SMOOTH) && k < triangles; k++)
        ((int *)PTRAT(mesh, SMOOTH))[k] = VaultSmooth[k];
    if (PTRAT(mesh, EDGES))
    {
        longer(mesh + EDGES, triangles);
        memset(PTRAT(mesh, EDGES), 7, triangles);
    }
    ((MeshFn)GAME(0x64250))(mesh);
    ((MeshHowFn)GAME(0x67070))(mesh, 1);
    ((MeshHowFn)GAME(0x68730))(mesh, 1);
    ((MeshFn)GAME(0x5D160))(mesh);
    return mesh;
}

/* Where the slope of a vault ends at its middle the triangles of the two do not quite meet: the one goes straight where the other has a corner more. Under the ground it is black behind that; under a sky the day shone in
 * through a crack of some centimetres. There what is level of the shape is made once more, black, a little higher (the hill over it begins 8 cm over the vault); how many corners that has */
static int Backed(int corners)
{
    int i, k, n = 0;
    for (i = 0; i + 2 < corners; i += 3)
    {
        const float *a = VaultPoints[i].p, *b = VaultPoints[i + 1].p, *c = VaultPoints[i + 2].p;
        float x = (b[1] - a[1]) * (c[2] - a[2]) - (b[2] - a[2]) * (c[1] - a[1]), y = (b[2] - a[2]) * (c[0] - a[0]) - (b[0] - a[0]) * (c[2] - a[2]), z = (b[0] - a[0]) * (c[1] - a[1]) - (b[1] - a[1]) * (c[0] - a[0]);
        /* (what stands upright would lie within the stone) */
        if (y * y < 0.15f * (x * x + y * y + z * z))
            continue;
        VaultSmooth[n / 3] = VaultSmooth[i / 3];
        for (k = 0; k < 3; k++, n++)
            VaultPoints[n] = VaultPoints[i + k], VaultPoints[n].p[1] += 7;
    }
    return n;
}

/* milliseconds since a time, which becomes now */
static double Since(LARGE_INTEGER *time)
{
    LARGE_INTEGER now, second;
    double spent;
    QueryPerformanceCounter(&now), QueryPerformanceFrequency(&second);
    spent = (now.QuadPart - time->QuadPart) * 1000.0 / second.QuadPart;
    *time = now;
    return spent;
}

/* A room under the open sky. The ground of a level is painted with layers, each with the name of its stuff and how much of it lies on every corner; the walls of a room are of a set. Where grass, turf, a forest's floor
 * or earth that is tilled is painted over a part of the room, it is a garden or a yard; where its walls are bare brick of the kind that has no plaster on any side, it is a street or a square. But a hall with plastered
 * walls or with slabs for a floor may have some earth in it too, and is a hall for all that. (Looked at in 1291 rooms of the 14 levels: 177 are open, all of them in four levels, and none is near the edge of the rule:
 * camera_report.md) */
#define TERRAIN 0x1C30          /* of a scene: its ground */
#define BLOCKS 0x80             /* of the ground: its blocks by their places (48 m each, 8 x 8 cells), how many across and behind one another; the middle of them all is the middle of the level */
#define BLOCKS_ACROSS 0x170
#define BLOCKS_BEHIND 0x174
#define PAINTS 0x40             /* of a block: how many layers, the layers: a name of 16 letters and the weights of 241 x 241 corners */
#define PAINT_LIST 0x48
#define PAINT_SIZE 0xE2F1
#define GROUND 0x800000         /* of a cell's walls: ground lies in it */
typedef struct { int cells, plaster, street; float green, slabs; } Place;

static void Walled(const char *set, Place *of)
{
    of->cells++;
    of->plaster += !_strnicmp(set, "GEWS_", 5) && strnlen(set, 16) > 10 && set[10] == 'P';
    of->street += !_strnicmp(set, "GEWS_UBB02", 11);
}

static int Open(const Place *of)
{
    float n = (float)max(1, of->cells);
    int hall = of->plaster >= 0.25f * n || of->slabs >= 0.12f * n;
    return of->green >= (hall ? 0.20f : 0.06f) * n || (of->street >= 0.15f * n && !hall);
}

/* what a layer is: 1 - it grows, 2 - slabs of a hall */
static int Stuff(const char *layer)
{
    static const char *const grows[] = {"grass", "grs", "frst", "farm"};
    char name[17];
    int i;
    memcpy(name, layer, 16), name[16] = 0;
    _strlwr_s(name, sizeof name);
    for (i = 0; i < 4; i++)
        if (strstr(name, grows[i]))
            return 1;
    return strstr(name, "pvmnb") ? 2 : 0;
}

/* how many rooms are open, and which. ground - the level has one of its own (else that of the one before it is still there, till the game takes it away a moment later) */
static int Sky(BYTE *graph, int ground, Place *places, BYTE *open)
{
    BYTE *level = PTRAT(graph, ROOMS_LEVEL), *scene = PTRAT(level, LEVEL_SCENE), *terrain = scene && ground ? PTRAT(scene, TERRAIN) : NULL, **blocks = terrain ? (BYTE **)PTRAT(terrain, BLOCKS) : NULL;
    const DWORD *room_of = (const DWORD *)PTRAT(graph, 0x28), *walls = (const DWORD *)PTRAT(level, LEVEL_WALLS);
    int across = (int)U32AT(level, LEVEL_ACROSS), down = (int)U32AT(level, LEVEL_DOWN), many = (int)U32AT(graph, 0x1C), wide = blocks ? (int)U32AT(terrain, BLOCKS_ACROSS) : 0, deep = blocks ? (int)U32AT(terrain, BLOCKS_BEHIND) : 0;
    int i, k, x, y, count = 0;
    for (i = 0; wide > 0 && deep > 0 && wide <= 64 && deep <= 64 && i < across * down; i++)
    {
        int column = i % across - (across - 8 * wide) / 2, row = i / across - (down - 8 * deep) / 2, room = (int)room_of[i] - 1, layers;
        const BYTE *block;
        if (room < 0 || room >= many || !(walls[i] & GROUND) || column < 0 || row < 0 || column >= 8 * wide || row >= 8 * deep || (block = blocks[row / 8 * wide + column / 8]) == NULL)
            continue;
        layers = PTRAT(block, PAINT_LIST) ? (int)U32AT(block, PAINTS) : 0;
        for (k = 0; k < layers && k < 256; k++)
        {
            const BYTE *layer = PTRAT(block, PAINT_LIST) + (size_t)k * PAINT_SIZE, *weight = layer + 16 + (row % 8 * 241 + column % 8) * 30;
            int stuff = Stuff((const char *)layer), sum = 0;
            if (!stuff)
                continue;
            for (y = 0; y < 30; y += 3)
                for (x = 0; x < 30; x += 3)
                    sum += weight[y * 241 + x];
            *(stuff == 1 ? &places[room].green : &places[room].slabs) += sum / 25500.0f;
        }
    }
    for (i = 0; i < many; i++)
        count += open[i] = (BYTE)Open(&places[i]);
    return count;
}

/* the level is put together: each cell of its rooms gets a top of stone */
static void Tops(BYTE *graph, BYTE **things, int count, int ground)
{
    BYTE *level = PTRAT(graph, ROOMS_LEVEL), *scene = level ? PTRAT(level, LEVEL_SCENE) : NULL, *library = scene ? PTRAT(scene, LIBRARY) : NULL, *builder = PTRAT(GAME(0x4F0800), 0);
    const DWORD *sets = level ? (const DWORD *)PTRAT(level, LEVEL_SETS) : NULL, *walls = level ? (const DWORD *)PTRAT(level, LEVEL_WALLS) : NULL, *room_of = (const DWORD *)PTRAT(graph, 0x28);
    int across = level ? (int)U32AT(level, LEVEL_ACROSS) : 0, down = level ? (int)U32AT(level, LEVEL_DOWN) : 0, many = (int)U32AT(graph, 0x1C), all = across * down, i, k, n = 0, made = 0, black = 0, pieces = 0, votes[KINDS] = {0}, most = KINDS - 1;
    BYTE **ours = NULL, *has = NULL, *pattern = NULL;
    Cell *cells = NULL;
    Room *rooms = NULL;
    Wall *stones = NULL;
    Place *places = NULL;
    BYTE *sky = NULL;
    float low = 1e9f, flat = 0;
    int open;                   /* (a level under the open sky, eck_open.c) */
    int yards = 0, outer = 0;   /* (its rooms that are under it, in one that is not; the other sides of the tops beside them) */
    LARGE_INTEGER time;
    double walls_took = 0, shapes_took = 0, meshes_took = 0;
    g_triangles = 0;
    InterlockedExchange(&g_lid_count, 0);
    if (!library || !sets || !walls || !builder || !room_of || PTRAT(level, LEVEL_ROOMS) != graph || across < 1 || down < 1 || across > 256 || down > 256 || many < 1 || many > 65536)
    {
        Log("ceiling none level=%p rooms=%d", (void *)level, many);
        return;
    }
    memset(g_stones, 0, sizeof g_stones);
    memset(g_asked, 0, sizeof g_asked);
    places = (Place *)calloc((size_t)many, sizeof(Place));
    sky = (BYTE *)calloc((size_t)many, 1);
    for (i = 0; places && i < all; i++)
        if (room_of[i] && (int)room_of[i] <= many)
        {
            BYTE *set = (sets[i] & 15) == 15 ? NULL : PTRAT(PTRAT(builder, 0xAD8), (sets[i] & 15) * 8);
            Walled(set ? (const char *)set + 8 : "", &places[room_of[i] - 1]);
        }
    ours = (BYTE **)malloc((size_t)all * 2 * sizeof(BYTE *));
    cells = (Cell *)calloc((size_t)all, sizeof(Cell));
    rooms = (Room *)calloc((size_t)many, sizeof(Room));
    has = (BYTE *)calloc((size_t)all, 1);
    stones = (Wall *)malloc((size_t)max(1, count) * sizeof(Wall));
    for (i = 0; ours && cells && rooms && has && i < count && n < all; i++)
    {
        BYTE *cell = things[i], *set;
        int column, row, number;
        Cell *of = &cells[n];
        if (!cell || memcmp(cell + NAME, "+Ceiling\0", 9))
            continue;
        column = (int)floorf(F32AT(cell, PLACE) / 600) + across / 2;
        row = (int)floorf(F32AT(cell, PLACE + 8) / 600) + down / 2;
        if (column < 0 || row < 0 || column >= across || row >= down || (of->room = (int)room_of[row * across + column] - 1) < 0 || of->room >= many)
            continue;
        of->number = row * across + column;
        number = sets[of->number] & 15;
        set = PTRAT(PTRAT(builder, 0xAD8), (number == 15 ? 0 : number) * 8);
        of->thing = cell;
        memcpy(of->place, cell + PLACE, 12);
        of->kind = set ? KindOf((const char *)set + 8) : KINDS - 1;
        of->flat = F32AT(cell, 0x14) + F32AT(cell, 0x34);
        of->low = F32AT(cell, 0x14) - F32AT(cell, 0x34);
        if (number != 15 && of->kind < KINDS)
            rooms[of->room].votes[of->kind]++;
        if (of->flat < 385)
            of->flat = 1e9f;        /* (nothing but what lies on walls and arches) */
        else
        {
            rooms[of->room].flat = max(rooms[of->room].flat, of->flat);
            if (of->low > 200)
                low = min(low, of->low);
        }
        has[of->number] = 1;
        n++;
    }
    open = !(U32AT(builder, WITH_BLACK) & 3);
    if (!open && places && sky)
        yards = Sky(graph, ground, places, sky);
    if (open && has)
    {
        n = 0;
        memset(has, 0, all);
        Lids(level, has, across, down);
        for (i = 0; i < many; i++)
            Lids(PTRAT(PTRAT(graph, 0x20), i * 0x54 + 0x34), has, across, down);
    }
    black = n;
    /* the cells that have none */
    for (i = 0; black && i < all && n < all; i++)
    {
        static const int step[4][2] = {{0, -1}, {-1, 0}, {0, 1}, {1, 0}};
        int column = i % across, row = i / across, room = (int)room_of[i] - 1;
        Cell *of = &cells[n];
        if (has[i] || !(walls[i] & BUILT) || (sets[i] & KIND_OF_CELL) == NO_CEILING || room < 0 || room >= many)
            continue;
        of->number = i, of->room = room, of->kind = KINDS - 1, of->low = low < 1e8f ? low : 264;
        of->flat = rooms[room].flat > 0 ? rooms[room].flat : of->low + 126;
        of->place[0] = (column - across / 2 + 0.5f) * 600, of->place[2] = (row - down / 2 + 0.5f) * 600;
        for (k = 0; k < 4; k++)
        {
            int c = column + step[k][0], r = row + step[k][1];
            if (c < 0 || r < 0 || c >= across || r >= down || room_of[r * across + c] != room_of[i])
                of->ends |= 1 << k;
        }
        n++;
    }
    for (i = black; i < n; i++)
        rooms[cells[i].room].flat = max(rooms[cells[i].room].flat, cells[i].flat);
    /* (a room whose walls are of none of the sets is as most of the level) */
    for (i = 0; i < n; i++)
        votes[cells[i].kind] += rooms[cells[i].room].votes[cells[i].kind] > 0;
    for (k = 0; k < KINDS; k++)
        if (votes[k] > votes[most])
            most = k;
    for (i = 0; rooms && i < many; i++)
        for (k = 0, rooms[i].kind = (short)most; k < KINDS; k++)
            if (rooms[i].votes[k] > rooms[i].votes[rooms[i].kind])
                rooms[i].kind = (short)k;
    for (i = 0; rooms && i < many; i++)
        rooms[i].flat += Kinds[rooms[i].kind].higher;
    /* the pieces of the walls, by their cells */
    for (i = 0; (n || g_lid_count) && stones && has && i < count; i++)
    {
        const BYTE *thing = things[i];
        const char *name = thing ? (const char *)thing + NAME : "";
        Wall *of = &stones[pieces];
        BYTE *set;
        int column, row, number;
        if (name[0] != '+' || (name[1] != 'W' && name[1] != 'C' && name[1] != 'T') || !PTRAT(thing, MODEL) || !memcmp(name, "+Ceiling", 8))
            continue;
        column = (int)floorf(F32AT(thing, PLACE) / 600) + across / 2, row = (int)floorf(F32AT(thing, PLACE + 8) / 600) + down / 2;
        if (column < 0 || row < 0 || column >= across || row >= down || !room_of[row * across + column] || (open && !has[row * across + column]))
            continue;
        of->cell = row * across + column;
        number = sets[of->cell] & 15;
        set = PTRAT(PTRAT(builder, 0xAD8), (number == 15 ? 0 : number) * 8);
        of->kind = set ? KindOf((const char *)set + 8) : KINDS - 1;
        of->model = PTRAT(thing, MODEL);
        memcpy(of->name, name, 16), of->name[16] = 0;
        memcpy(of->way, thing + WAY, sizeof of->way);
        pieces++;
    }
    /* what lies under a lid: its walls tell how high it is */
    for (i = 0; open && i < pieces; i++)
    {
        static Point points[2000];
        int corners;
        if (!pattern)
            pattern = BlackOn((const BYTE *)stones[i].model);
        for (k = 0; k < i && k < 200 && stones[k].model != stones[i].model; k++)
            ;
        if (k < i && k < 200)
            continue;
        for (k = 0, corners = VaultModel(stones[i].model, VAULT_BLACK, points, sizeof points / sizeof points[0]); k < corners; k++)
            flat = max(flat, points[k].p[1]), low = min(low, points[k].p[1] > 200 ? points[k].p[1] : low);
    }
    for (i = 0; open && pattern && flat > 385 && low < flat && i < all && n < all; i++)
    {
        int number = sets[i] & 15, room = (int)room_of[i] - 1;
        BYTE *set = PTRAT(PTRAT(builder, 0xAD8), (number == 15 ? 0 : number) * 8);
        Cell *of = &cells[n];
        if (!has[i] || !(walls[i] & BUILT) || (sets[i] & KIND_OF_CELL) == NO_CEILING || room < 0 || room >= many)
            continue;
        of->number = i, of->room = room, of->own = 1, of->low = low, of->flat = flat;
        of->kind = set ? KindOf((const char *)set + 8) : KINDS - 1;
        of->place[0] = (i % across - across / 2 + 0.5f) * 600, of->place[2] = (i / across - down / 2 + 0.5f) * 600;
        /* (it does not rise over a wide room: a hill lies over it that people walk on) */
        rooms[room].flat = flat, rooms[room].plain = 1, rooms[room].kind = (short)of->kind;
        n++;
    }
    if (!n)
        InterlockedExchange(&g_lid_count, 0);
    QueryPerformanceCounter(&time);
    if (n && stones && VaultBegin(cells, n, rooms, room_of, across, down, stones, pieces))
    {
        if (yards)
            VaultSky(sky);
        for (i = 0; i < many; i++)
            if (rooms[i].flat > 0 && PTRAT(PTRAT(graph, 0x20), i * 0x54 + 0x34))
                Bearing(PTRAT(PTRAT(graph, 0x20), i * 0x54 + 0x34), 0);
        for (i = 0, Hills(open ? level : NULL); open && i < many; i++)
            Hills(PTRAT(PTRAT(graph, 0x20), i * 0x54 + 0x34));
        VaultRise();
    }
    else
        n = 0;
    walls_took = Since(&time);
    for (i = 0; i < n; i++)
    {
        Room *room = &rooms[cells[i].room];
        BYTE *stone = StoneOf(library, room->kind), *mesh, *begin = cells[i].thing ? cells[i].thing : cells[0].thing ? cells[0].thing : pattern;
        int corners;
        if (!stone)
            stone = StoneOf(library, KINDS - 1);
        if (!stone || (yards && sky[cells[i].room]))
            continue;
        meshes_took += Since(&time);
        corners = VaultShape(&cells[i], g_bands);
        shapes_took += Since(&time);
        if (corners < 3 || (mesh = Make(begin, cells[i].place, stone, corners)) == NULL)
            continue;
        g_triangles += corners / 3;
        ours[made++] = mesh;
        corners = yards ? VaultOuter(&cells[i], corners) : open ? Backed(corners) : 0;
        if (corners > 2 && (mesh = Make(begin, cells[i].place, NULL, corners)) != NULL)
            ours[made++] = mesh, outer++;
    }
    if (made)
        ((ToRoomsFn)GAME(0x148280))(graph, ours, made);
    else
        InterlockedExchange(&g_lid_count, 0);
    /* (all that is there when a level has been put together is told where it lies in the world; these come later) */
    for (i = 0; i < made; i++)
        ((MeshFn)GAME(0x50EB0))(ours[i]);
    meshes_took += Since(&time);
    Log("ceiling cells=%d without=%d lids=%ld open=%d of %d rooms, black sides=%d triangles=%d pillars=%d %s", made - outer, open ? 0 : n - black, g_lid_count, yards, many, outer, g_triangles, VaultPillars(), VaultTold());
    Log("ceiling took walls=%.0f shapes=%.0f meshes=%.0f ms", walls_took, shapes_took, meshes_took);
    VaultEnd();
    free(ours), free(cells), free(rooms), free(has), free(stones), free(places), free(sky);
}

/* the level whose walls stand and whose ground is not read yet: the graph of its rooms, all that it is made of */
static struct { BYTE *graph, **things; int count; } g_built;

static void ToRooms(BYTE *graph, BYTE **things, int count)
{
    ((ToRoomsFn)GAME(0x148280))(graph, things, count);
    free(g_built.things);
    g_built.graph = NULL;
    g_built.things = (BYTE **)malloc((size_t)max(count, 1) * sizeof(BYTE *));
    if (g_built.things && count > 0)
    {
        memcpy(g_built.things, things, (size_t)count * sizeof(BYTE *));
        g_built.graph = graph, g_built.count = count;
    }
}

typedef char (*GroundFn)(void *name);
static char GroundRead(void *name)
{
    char ground = ((GroundFn)GAME(0x17FDC0))(name);
    BYTE *graph = g_built.graph;
    int i;
    g_built.graph = NULL;
    /* (the first level may come while the module still begins: on a computer that has much else to do that takes long) */
    for (i = 0; i < 1500 && g_ready == 1; i++)
        Sleep(10);
    if (g_ready != 2 || !graph)
        return ground;
    __try
    {
        LARGE_INTEGER time;
        QueryPerformanceCounter(&time);
        Tops(graph, g_built.things, g_built.count, ground);
        Log("ceiling made in %.1f ms", Since(&time));
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("ceiling off reason=fault");
        g_ready = -1;
        InterlockedExchange(&g_lid_count, 0);   /* (the lid is seen again) */
    }
    return ground;
}

/* The scattered light is kept in a volume of cubes of 20 cm that ends at 3.4 m in most levels, below the tops of the rooms: they take the light of the air 1.8 m under them. `at` - the middle of the thing */
#define LAYERS 0xF8
#define UNDER 180.0f
typedef void (*InVolumeFn)(BYTE *volume, float *out, const float *at, char low);
static void InVolume(BYTE *volume, float *out, const float *at, char low)
{
    ((InVolumeFn)GAME(0x1F3C80))(volume, out, at, low);
    if (CeilingIs((const BYTE *)at - MIDDLE_THERE) && U32AT(volume, LAYERS))
        out[1] -= UNDER / ((float)(int)U32AT(volume, LAYERS) * 20);
}

int CeilingIs(const BYTE *thing) { return *(const ULONG64 *)(thing + NAME) == *(const ULONG64 *)Ours && *(const ULONG64 *)(thing + NAME + 8) == *(const ULONG64 *)(Ours + 8); }
int CeilingOuter(const BYTE *thing) { return *(const ULONG64 *)(thing + NAME) == *(const ULONG64 *)Outer && *(const ULONG64 *)(thing + NAME + 8) == *(const ULONG64 *)(Outer + 8); }

/* for a view along the ground of this part of the level: under a sky there are none, but for those that have a lid */
int CeilingSeen(BYTE *part)
{
    BYTE *scene = PTRAT(part, LEVEL_SCENE), *env = scene ? PTRAT(scene, 0x1C08) : NULL;
    return g_on && (g_lid_count || !(env && env[0x329]));
}

/* 1 - the thing is not to be drawn: a top where none are seen (tops), a lid where they are */
int CeilingOut(const BYTE *thing, int tops)
{
    int i;
    if (!tops)
        return CeilingIs(thing) || CeilingOuter(thing);
    for (i = 0; i < g_lid_count; i++)
        if (g_lids[i] == thing)
            return 1;
    return 0;
}

void CeilingStart(BYTE *image)
{
    if (!PlacesRight(image, Places, sizeof Places / sizeof Places[0], "ceiling"))
        return;
    if (!Lead(VOLUME_CALL, 0x1F3C80, (void *)InVolume) || !Lead(GROUND_CALL, 0x17FDC0, (void *)GroundRead) || !Lead(ROOMS_CALL, 0x148280, (void *)ToRooms))
    {
        Log("ceiling off reason=no-page");
        return;
    }
    InterlockedExchange(&g_ready, 1);
}

void CeilingLate(void)
{
    if (g_ready != 1)
        return;
    if (HideTops())
        Log("ceiling on turn=%p", (void *)&g_on);
    else
        Log("ceiling off reason=views");
    InterlockedExchange(&g_ready, HideTops() ? 2 : -1);
}
