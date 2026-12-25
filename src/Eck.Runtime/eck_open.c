/*
 * Levels under the open sky (0.9.75, the user's point 59).
 *
 * The game draws a level by its rooms: what cannot be seen from the room the player is in through its doorways is covered with black, and so is all that lies over the walls, up to the next room. Under
 * the ground that is right. On an island with a town, under a sky, every house would be a black box with a wall round it, and from inside of one the world would be gone.
 *
 * While a level is built (FUN_100148790) every cell that has walls gets pieces of black over it (FUN_100145C90, FUN_100146A50), and each room two meshes of them: one lies over its walls and is always
 * drawn, the other covers the whole of it while it cannot be seen (FUN_100142900, FUN_1001444A0). Whether there are any says a word of the builder (+0xAE8, taken from the scene's +0x1E34); which rooms
 * can be seen is found anew each frame (FUN_100143C20). For the levels the kit names there is no black, and the rooms under the sky - those that have a cell of the kind without a ceiling (LevelMaker) -
 * are always seen. The houses go on as the game does it: what is inside is drawn when the player is there or looks in through the door. The rooms stay as they are: the creatures find their ways by them.
 *
 * Roofs. The game takes a roof away from over the player (FUN_100090710: a node with 0x60000000 in its flags fades while the box round it - not the roof itself - is over him), smoothly, by a bit of
 * the node (+0x23C, 1). The box of a crooked house covers half a street, so here it goes by the cells of the house: the kit tells which they are (eck_open.txt, OpenLevels.cs). A tower goes while it
 * stands between the camera and the player. In the views over the shoulder and out of the eyes (eck_camera.c) every roof stays: there one looks at it from below. A mesh belongs to the room the
 * middle of its box is in (FUN_100148280); the kit writes a middle that lies in the street, so that a roof is drawn with the street, and where it truly is is told when the level is there. (Its own middle, +0x10, stays as it
 * is: a level that comes back from a save gives its nodes to the rooms after that, by just this one. Till 0.9.77 it was changed too, and after F9 the towers were gone: they stand in cells of no room)
 *
 * Rooms on a hill (0.9.79). By the cells a place on the hill over the crypt is in the hall below. The hand reaches only what is in his own room or in the next one through an open door (FUN_100143290): a sword
 * dropped a step away was in another one there and could not be picked up. And between the halls there are cells of no room at all: for them that function reads what lies before its list of rooms. SEEN: with
 * the pointer over anything, an exception in every picture, and the player stood still till the pointer was taken away. Now the hill is a place under the sky, and such a cell belongs to the street.
 *
 * What is small and far. A view along the ground has a quarter of the island before it, and the game draws every stone and every jug with a call of its own: 4 frames a second with the town ahead, three
 * quarters of the time in the driver under FUN_10004e610 (SEEN, sampled): 14 000 things in sight. What lies behind the end of the haze or would be a few dots on the screen is left out there
 * (FUN_100058cd0 has just said what is in sight), and in the map of the sun's shadows as well.
 *
 * SEEN: 64 x 64 cells with houses in them - no black, 100 frames a second as before (research/evidence/level_design_report.md).
 */
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include "eck_game.h"
#include "eck_camera.h"
#include "eck_open.h"
#include "eck_hide.h"
#include "eck_far.h"

#define BUILDER 0x4F0800        /* what puts the cells of a level together; made for the first level, kept for the next ones */
#define WITH_BLACK 0xAE8        /* of the builder: its two lowest bits */
/* of a level: its cells' sets, the graph of its rooms */
#define LEVEL_ACROSS 0x2E8
#define LEVEL_DOWN 0x2EC
#define LEVEL_WALLS 0x2D8         /* four bits for a side of a cell: above, left, below, right; 7 - a wall from end to end */
#define LEVEL_SETS 0x2F8
#define LEVEL_ROOMS 0x320
#define KIND_OF_CELL 0x1F0000   /* of the sets: the kind of the cell's special piece */
#define NO_CEILING 0x10000
/* of the graph of the rooms: its cells across and down, how many rooms, their list, which one a cell is in (from 1); of a room: how it is shown now, how it should be (2 - whole), its part of the scene */
#define ACROSS 0x10
#define DOWN 0x14
#define ROOMS 0x1C
#define ROOM_LIST 0x20
#define ROOM_OF_CELL 0x28
#define ROOM_SIZE 0x54
#define SHOWN 0x2C
#define TO_SHOW 0x30
#define PART 0x34
#define PART_SHOWN 0x318

/* of a node of the scene: the last of those that hang on it, their list, its name; the box round it: the middle in its own space and in the level's, the radius, half its size; what fades it */
#define HANGS 0x118
#define HANG_LIST 0x120
#define NAME 0x140
#define MIDDLE 0x10
#define MIDDLE_THERE 0x20
#define RADIUS 0x2C
#define HALF 0x30
#define FADING 0x23C
/* where the one the game looks at stands: the root of his body (+0x64 its place); the camera of the view */
#define LOOKED_AT 0x49C9E0
#define VIEW 0x4EFC90

static const Site Places[] = {
    {"LevelRead", 0x17FEA0, 24, "55 48 89 E5 48 8D 64 24 B0 48 89 5D D0 48 89 75 D8 48 89 CB 48 89 D6 48"},
    {"LevelBuilt", 0x148790, 24, "55 48 89 E5 48 8D A4 24 40 FF FF FF 48 89 9D 78 FF FF FF 48 89 75 80 48"},
    {"Builder", 0x148060, 24, "53 48 8D 64 24 E0 48 89 CB 48 83 3D 8F 87 3A 00 00 75 39 BA 01 00 00 00"},
};
/* of a part of the scene: the scene */
#define SCENE_OF 0x220
#define SCENE_SEEN 0x1F0        /* of the view: the scene it shows */

static const Site Between[] = {{"SameRoom", 0x143290, 24, "53 57 56 48 8D 64 24 D0 48 89 CB 48 89 D6 4C 89 C7 F3 0F 10 06 F3 0F 59"}};

static const Site Seen[] = {{"RoomsSeen", 0x143C20, 24, "53 57 56 41 54 41 55 41 56 41 57 48 8D 64 24 90 48 89 4C 24 20 49 89 D7"}};

#define MOST 32
static char g_open[MOST][17];
static int g_count, g_ready;
static char g_name[17];                 /* the name of the one that is in */
static volatile LONG g_whole;           /* the level that is in, or comes in now, is one of them */
#define MOST_ROOMS 4096
static BYTE *volatile g_graph;          /* its rooms, and which of them are under the sky */
static BYTE g_sky[MOST_ROOMS];
static short g_span[MOST_ROOMS][4];      /* the first and the last column and row of a room */

/* a roof or a tower: of which level, its node's name, its true box, the cells under it (a tower has none). `over` - a hill over a cellar: whoever is higher stands on it (0 - nobody stands on this one) */
#define MOST_ROOFS 512
#define CELLS 128
typedef struct { char level[17], name[17]; float lo[3], hi[3], over; int count; short cell[CELLS][2]; BYTE *node; } Roof;
static Roof *g_roofs;
static int g_roof_count;

typedef __int64 (*ReadFn)(void *stream, const char *name);
typedef void (*BuildFn)(void *to, BYTE *level, void *things);
typedef BYTE *(*BuilderFn)(BYTE *level);
typedef char (*SeenFn)(BYTE *rooms, char *settled);
typedef __int64 (*BetweenFn)(BYTE *rooms, const float *from, const float *to);
static volatile BetweenFn g_between;
static volatile ReadFn g_read;
static volatile BuildFn g_build;
static volatile SeenFn g_seen;

/* in the main thread: the level of this name comes in now, from the game's package or from a save (the only way there is) */
static __int64 LevelRead(void *stream, const char *name)
{
    int i, whole = 0;
    while (!g_read)
        Sleep(0);
    for (i = 0; name && i < g_count; i++)
        if (!_strnicmp(g_open[i], name, 16))
            whole = 1;
    memset(g_name, 0, sizeof g_name);
    if (whole)
        strncpy_s(g_name, sizeof g_name, name, 16);
    InterlockedExchange(&g_whole, whole);
    if (whole)
        Log("open level %.16s under the sky", name);
    return g_read(stream, name);
}

/* the views along the ground: where one looks from, where the haze ends, and by which part of the way to a thing its radius is too little to be seen; the thinner towards the end of the haze the more */
#define NEAR_ENOUGH 2000.0f
#define SMALL 0.006f
static struct { int on; const BYTE *scene; float eye[3], end; } g_look;

/* The houses hide half a town from one who stands in its street. A line of sight is stopped where it goes through a whole wall of a house lower than its eaves; a thing is behind the houses when the lines
 * to its left, to its right and to its top are. (The cells of the houses and their eaves are those of the roofs) */
#define MOST_CELLS 16384
static BYTE g_house[MOST_CELLS], g_shut[MOST_CELLS];    /* the roof over a cell, from 1; its sides with a whole wall */
static int g_across, g_down;                            /* 0 - not known: nothing is taken for hidden */

static DWORD g_walls[MOST_CELLS];                       /* as the level has them: they are written over while its rooms are put together */
static int g_walls_across, g_walls_down;
static void Walls(BYTE *level)
{
    const DWORD *walls = (const DWORD *)PTRAT(level, LEVEL_WALLS);
    int across = (int)U32AT(level, LEVEL_ACROSS), down = (int)U32AT(level, LEVEL_DOWN);
    g_walls_across = g_walls_down = 0;
    if (!walls || across < 2 || down < 2 || across > MOST_CELLS || down > MOST_CELLS || across * down > MOST_CELLS)
        return;
    memcpy(g_walls, walls, (size_t)(across * down) * 4);
    g_walls_across = across, g_walls_down = down;
}

static void Houses(BYTE *rooms)
{
    const DWORD *walls = g_walls;
    int across = (int)U32AT(rooms, ACROSS), down = (int)U32AT(rooms, DOWN), i, k, whole = 0, odd = 0;
    g_across = g_down = 0;
    if (!g_walls_across || across != g_walls_across || down != g_walls_down)
        return;
    memset(g_house, 0, sizeof g_house);
    memset(g_shut, 0, sizeof g_shut);
    /* (a wall stands between two cells and both of them say so; one that only one of them knows of is left alone, and many such ones tell that this is not what it was taken for) */
    for (i = 0; i < across * down; i++)
        for (k = 0; k < 2; k++)
        {
            int beside = k ? i - 1 : i - across, here = (walls[i] >> (4 * k) & 15) == 7, there;
            if (k ? !(i % across) : i < across)
                continue;
            there = (walls[beside] >> (4 * k + 8) & 15) == 7;
            if (here && there)
                g_shut[i] |= 1 << k, g_shut[beside] |= 4 << k, whole++;
            else if (here || there)
                odd++;
        }
    if (odd * 4 > whole)
        whole = 0, memset(g_shut, 0, sizeof g_shut);
    for (i = 0; i < g_roof_count && i < 255; i++)
        for (k = 0; k < g_roofs[i].count && !_stricmp(g_roofs[i].level, g_name); k++)
            if (g_roofs[i].cell[k][0] >= 0 && g_roofs[i].cell[k][0] < across && g_roofs[i].cell[k][1] >= 0 && g_roofs[i].cell[k][1] < down)
                g_house[g_roofs[i].cell[k][1] * across + g_roofs[i].cell[k][0]] = (BYTE)(i + 1);
    g_across = across, g_down = down;
    Log("open walls=%d odd=%d", whole, odd);
}

static int Stopped(float x, float top, float z, float until)
{
    float ox = g_look.eye[0] / 600 + g_across / 2, oz = g_look.eye[2] / 600 + g_down / 2, dx = x / 600 + g_across / 2 - ox, dz = z / 600 + g_down / 2 - oz;
    int c = (int)floorf(ox), r = (int)floorf(oz), steps;
    float across = fabsf(dx) > 1e-6f ? 1 / fabsf(dx) : 1e9f, down = fabsf(dz) > 1e-6f ? 1 / fabsf(dz) : 1e9f;
    float next_c = (dx > 0 ? c + 1 - ox : ox - c) * across, next_r = (dz > 0 ? r + 1 - oz : oz - r) * down;
    for (steps = 0; steps < 64; steps++)
    {
        int c2 = c, r2 = r, side, roof;
        float t;
        if (next_c < next_r)
            t = next_c, next_c += across, side = dx > 0 ? 3 : 1, c2 += dx > 0 ? 1 : -1;
        else
            t = next_r, next_r += down, side = dz > 0 ? 2 : 0, r2 += dz > 0 ? 1 : -1;
        if (t >= until)
            return 0;
        if (c >= 0 && r >= 0 && c < g_across && r < g_down && c2 >= 0 && r2 >= 0 && c2 < g_across && r2 < g_down && (g_shut[r * g_across + c] >> side & 1))
        {
            roof = g_house[r2 * g_across + c2] ? g_house[r2 * g_across + c2] : g_house[r * g_across + c];
            if (roof && g_look.eye[1] + (top - g_look.eye[1]) * t < g_roofs[roof - 1].lo[1])
                return 1;
        }
        c = c2, r = r2;
    }
    return 0;
}

static int BehindHouses(const float *ball)
{
    float dx = ball[0] - g_look.eye[0], dz = ball[2] - g_look.eye[2], flat = sqrtf(dx * dx + dz * dz), wide = ball[3], until;
    if (!g_across || wide > 800 || flat < wide + 650)
        return 0;
    until = (flat - wide - 50) / flat;
    dx *= wide / flat, dz *= wide / flat;
    return Stopped(ball[0] - dz, ball[1] + wide, ball[2] + dx, until) && Stopped(ball[0] + dz, ball[1] + wide, ball[2] - dx, until);
}

/* ball: the middle and the radius. Behind the end of the haze (eck_camera.c), or a few dots on the screen */
static int OutOfSight(const float *ball)
{
    float x = ball[0] - g_look.eye[0], y = ball[1] - g_look.eye[1], z = ball[2] - g_look.eye[2], away = x * x + y * y + z * z, least, end = g_look.end + ball[3];
    if (away < NEAR_ENOUGH * NEAR_ENOUGH)
        return 0;
    if (away > end * end)
        return 1;
    least = SMALL * (1 + 3 * away / (g_look.end * g_look.end));
    return ball[3] * ball[3] < away * least * least;
}

/* before the things of a part of the level are looked through: 1 - it is for a view along the ground. (Of the level alone: the figure in the bag and every thing beside it lie in small scenes of their own, near the
 * zero of their space; they were taken for something small and far away, and 0.9.75 drew an empty bag on the island) */
int OpenLook(BYTE *sector)
{
    BYTE *view = PTRAT(GAME(VIEW), 0), *scene = PTRAT(sector, SCENE_OF), *env = scene ? PTRAT(scene, 0x1C08) : NULL, *camera = view ? PTRAT(view, 0x1C0) : NULL;
    if (!camera || CameraView() == VIEW_GAME)
        return g_look.on = 0;
    if (!scene || scene != PTRAT(view, SCENE_SEEN))
        return 0;
    g_look.scene = scene;
    memcpy(g_look.eye, camera + 0x64, 12);
    g_look.end = env && env[0x329] && F32AT(env, 0x38) > 1000 ? F32AT(env, 0x38) : 1e9f;
    return g_look.on = 1;
}

/* behind the haze, a few dots, drawn by its light copy (eck_far.c), or - when the card does not tell what is hidden (eck_hide.c) - behind the houses */
int OpenBehind(const float *ball)
{
    float x = ball[0] - g_look.eye[0], y = ball[1] - g_look.eye[1], z = ball[2] - g_look.eye[2];
    return FarHas((const BYTE *)ball - 0x20, ball[3], x * x + y * y + z * z) || OutOfSight(ball) || (!HideReady() && g_whole && BehindHouses(ball));
}

/* the kit's own country, or a level with no rooms to speak of: the open arenas, a yard */
int OpenCountry(void)
{
    const BYTE *player = PTRAT(GAME(PLAYER), 0), *level = player ? PTRAT(player, 0x1000) : NULL, *rooms = level ? PTRAT(level, LEVEL_ROOMS) : NULL;
    return g_whole || (rooms && U32AT(rooms, ROOMS) <= 3);
}

int OpenUnderSky(const BYTE *part)
{
    const BYTE *rooms = g_graph, *room = rooms ? PTRAT(rooms, ROOM_LIST) : NULL;
    int n = rooms ? (int)U32AT(rooms, ROOMS) : 0, i;
    if (!g_whole)
        return 1;
    for (i = 0; room && i < n && i < MOST_ROOMS; i++, room += ROOM_SIZE)
        if (PTRAT(room, PART) == part)
            return g_sky[i];
    return 0;
}

int OpenRoof(const BYTE *node)
{
    int i;
    if (!g_whole || (memcmp(node + NAME, "Roof", 4) && memcmp(node + NAME, "Tower", 5)))
        return 0;
    for (i = 0; i < g_roof_count; i++)
        if (g_roofs[i].node == node)
            return !(g_roofs[i].over > 0) || (U32AT(node, 0x0C) & 0x200000) != 0;       /* (not the plants on a hill) */
    return 0;
}

/* over a room under the ground one may stand on its hill. (Till 0.9.78 that began 60 cm under its highest place: lower down the hill melted away under him who stood on it, and he hung in the air over the crypt) */
static int OnTop(const Roof *r, float height) { return height > (r->over > 0 ? r->over : r->hi[1] - 60); }

/* the room of a place (from 1), 0 - it is in none; and whether that is in a cellar, above its ceiling */
static int RoomAt(const float *at, int *above)
{
    const BYTE *rooms = g_graph;
    const DWORD *of = rooms ? (const DWORD *)PTRAT(rooms, ROOM_OF_CELL) : NULL;
    int across = rooms ? (int)U32AT(rooms, ACROSS) : 0, down = rooms ? (int)U32AT(rooms, DOWN) : 0, c = (int)floorf(at[0] / 600) + across / 2, r = (int)floorf(at[2] / 600) + down / 2, room;
    *above = 0;
    if (!of || c < 0 || r < 0 || c >= across || r >= down || (room = (int)of[r * across + c]) <= 0 || room > MOST_ROOMS)
        return 0;
    *above = g_across == across && g_down == down && g_house[r * across + c] && OnTop(&g_roofs[g_house[r * across + c] - 1], at[1]);
    return room;
}

int OpenHere(const float *at)
{
    int above = 0, room = g_whole ? RoomAt(at, &above) : 0;
    return !room || g_sky[room - 1] || above;
}

/* 1 - the place lies in one of the cells of the level at all */
static int InCells(const BYTE *rooms, const float *at)
{
    int across = (int)U32AT(rooms, ACROSS), down = (int)U32AT(rooms, DOWN);
    float c = at[0] / 600 + across / 2, w = at[2] / 600 + down / 2;
    return c >= 0 && w >= 0 && c < across && w < down;
}

/* 1 - somebody at `from` could reach `to` */
static __int64 SameRoom(BYTE *rooms, const float *from, const float *to)
{
    while (!g_between)
        Sleep(0);
    /* (the pointer may be on the sea far out, behind the last of the cells: the game looks for its cell all the same, before the beginning of their list) */
    if (rooms && (!InCells(rooms, from) || !InCells(rooms, to)))
        return 0;
    if (g_whole && rooms && rooms == g_graph)
    {
        int above[2], room = RoomAt(from, &above[0]);
        RoomAt(to, &above[1]);
        if (!room || above[0] || above[1])
            return OpenHere(from) && OpenHere(to);
    }
    return g_between(rooms, from, to);
}

static Roof *Hill(void)
{
    int i;
    for (i = 0; g_whole && g_across && i < g_roof_count; i++)
        /* (the plants on it have a node of their own) */
        if (g_roofs[i].node && g_roofs[i].over > 0 && g_roofs[i].count && (U32AT(g_roofs[i].node, 0x0C) & 0x200000))
            return &g_roofs[i];
    return NULL;
}

int OpenHalf(int down) { return (down ? g_down : g_across) / 2; }

float OpenBeside(const float *at)
{
    const Roof *r = Hill();
    int c = (int)floorf(at[0] / 600) + g_across / 2, w = (int)floorf(at[2] / 600) + g_down / 2, k;
    for (k = 0; r && k < r->count; k++)
        if (abs(r->cell[k][0] - c) <= 1 && abs(r->cell[k][1] - w) <= 1)
            return r->over;
    return 0;
}

const BYTE *OpenHillNode(short (**cells)[2], int *count)
{
    Roof *r = Hill();
    *cells = r ? r->cell : NULL;
    *count = r ? r->count : 0;
    return r ? r->node : NULL;
}

float OpenHill(float box[4])
{
    const Roof *r = Hill();
    int k, lo[2], hi[2];
    if (!r)
        return 0;
    lo[0] = hi[0] = r->cell[0][0], lo[1] = hi[1] = r->cell[0][1];
    for (k = 1; k < r->count; k++)
    {
        lo[0] = min(lo[0], r->cell[k][0]), lo[1] = min(lo[1], r->cell[k][1]);
        hi[0] = max(hi[0], r->cell[k][0]), hi[1] = max(hi[1], r->cell[k][1]);
    }
    for (k = 0; k < 2; k++)
        box[k] = (lo[k] - OpenHalf(k)) * 600.0f, box[2 + k] = (hi[k] + 1 - OpenHalf(k)) * 600.0f;
    return r->over;
}

/* the map of the sun's shadows takes in all that lies in its light: what cannot be seen throws no shadow that could be, nor what is in a house that is not drawn - its roof and its walls to the street do
 * (eck_shade.c; in the game's own view all of it does) */
#define PART_OF 0x130
int OpenCasts(BYTE *thing, const float *ball)
{
    BYTE *part = PTRAT(thing, PART_OF);
    if (!g_look.on || !part || PTRAT(part, SCENE_OF) != g_look.scene)
        return 1;
    return !(g_whole && part && !U32AT(part, PART_SHOWN)) && !OutOfSight(ball);
}

/* a call of the game's goes to ours */
int Lead(DWORD call, DWORD was, void *ours)
{
    BYTE *at = GAME(call), *page = NearPage();
    int way;
    DWORD old;
    if (!page || at[0] != 0xE8 || at + 5 + *(int *)(at + 1) != GAME(was))
        return 0;
    page[0] = 0x48, page[1] = 0xB8, page[10] = 0xFF, page[11] = 0xE0;       /* mov rax, ours; jmp rax */
    memcpy(page + 2, &ours, 8);
    if (!VirtualProtect(page, 0x1000, PAGE_EXECUTE_READ, &old) || !VirtualProtect(at, 5, PAGE_EXECUTE_READWRITE, &old))
        return 0;
    way = (int)(page - (at + 5));
    memcpy(at + 1, &way, 4);
    VirtualProtect(at, 5, old, &old);
    FlushInstructionCache(GetCurrentProcess(), at, 5);
    return 1;
}

/* the nodes of the roofs, among those that hang on a room or on the level itself */
static int FindRoofs(BYTE *on)
{
    int n = on ? (int)U32AT(on, HANGS) : -1, i, k, a, found = 0;
    BYTE *list = on ? PTRAT(on, HANG_LIST) : NULL;
    for (i = 0; list && i <= n && n < 100000; i++)
    {
        BYTE *node = PTRAT(list, i * 8);
        if (!node || (memcmp(node + NAME, "Roof", 4) && memcmp(node + NAME, "Tower", 5)))
            continue;
        for (k = 0; k < g_roof_count; k++)
        {
            Roof *r = &g_roofs[k];
            float half[3];
            if (strncmp(r->name, (char *)node + NAME, 16) || _stricmp(r->level, g_name))
                continue;
            r->node = node;
            found++;
            /* What one stands on is asked for by the box in its own space, its middle +0x10 with this half: the file's own holds it. (0.9.78 wrote the true half beside the file's middle, and along two sides of the
               hill over the crypt, five metres wide, one fell through it) */
            if (U32AT(node, 0x0C) & 0x200000)
                continue;
            for (a = 0; a < 3; a++)
            {
                F32AT(node, MIDDLE_THERE + a * 4) = (r->lo[a] + r->hi[a]) / 2;
                half[a] = F32AT(node, HALF + a * 4) = (r->hi[a] - r->lo[a]) / 2;
            }
            F32AT(node, RADIUS) = sqrtf(half[0] * half[0] + half[1] * half[1] + half[2] * half[2]);
        }
    }
    return found;
}

static void LevelBuilt(void *to, BYTE *level, void *things)
{
    int k;
    while (!g_build)
        Sleep(0);
    __try
    {
        BYTE *builder = ((BuilderFn)GAME(0x148060))(level);
        if (builder)
            U32AT(builder, WITH_BLACK) = g_whole ? U32AT(builder, WITH_BLACK) & ~3u : U32AT(builder, WITH_BLACK) | 3u;
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("open fault builder");
    }
    g_graph = NULL;
    g_across = g_walls_across = 0;
    for (k = 0; k < g_roof_count; k++)
        g_roofs[k].node = NULL;
    if (g_whole)
        __try
        {
            Walls(level);
        }
        __except (EXCEPTION_EXECUTE_HANDLER)
        {
            Log("open fault walls");
        }
    g_build(to, level, things);
    if (!g_whole)
        return;
    __try
    {
        BYTE *rooms = PTRAT(level, LEVEL_ROOMS), *room = PTRAT(rooms, ROOM_LIST);
        DWORD *sets = (DWORD *)PTRAT(level, LEVEL_SETS), *of = (DWORD *)PTRAT(rooms, ROOM_OF_CELL), cells = U32AT(rooms, ACROSS) * U32AT(rooms, DOWN), i;
        int count = 0, roofs = FindRoofs(PTRAT(rooms, 8));
        memset(g_sky, 0, sizeof g_sky);
        for (i = 0; sets && of && i < cells; i++)
            if ((sets[i] & KIND_OF_CELL) == NO_CEILING && of[i] && of[i] <= MOST_ROOMS && !g_sky[of[i] - 1])
                g_sky[of[i] - 1] = 1, count++;
        for (i = 0; i < MOST_ROOMS; i++)
            g_span[i][0] = g_span[i][1] = 32000, g_span[i][2] = g_span[i][3] = -1;
        for (i = 0; of && i < cells; i++)
            if (of[i] && of[i] <= MOST_ROOMS)
            {
                short *span = g_span[of[i] - 1], c = (short)(i % U32AT(rooms, ACROSS)), r = (short)(i / U32AT(rooms, ACROSS));
                span[0] = min(span[0], c), span[1] = min(span[1], r), span[2] = max(span[2], c), span[3] = max(span[3], r);
            }
        for (i = 0; room && i < U32AT(rooms, ROOMS) && i < MOST_ROOMS; i++)
            roofs += FindRoofs(PTRAT(room, i * ROOM_SIZE + PART));
        Log("open rooms=%d sky=%d roofs=%d", (int)U32AT(rooms, ROOMS), count, roofs);
        Houses(rooms);
        /* (between the halls under a hill there are cells of no room: they go to the street, the largest of those under the sky) */
        {
            static int size[MOST_ROOMS];
            float box[4];
            DWORD street = 0;
            int half[2] = {(int)U32AT(rooms, ACROSS) / 2, (int)U32AT(rooms, DOWN) / 2}, gone = 0;
            memset(size, 0, sizeof size);
            for (i = 0; of && i < cells; i++)
                if (of[i] && of[i] <= MOST_ROOMS && g_sky[of[i] - 1] && ++size[of[i] - 1] > (street ? size[street - 1] : 0))
                    street = of[i];
            for (i = 0; of && street && OpenHill(box) > 0 && i < cells; i++)
            {
                float x = ((int)(i % U32AT(rooms, ACROSS)) - half[0] + 0.5f) * 600, z = ((int)(i / U32AT(rooms, ACROSS)) - half[1] + 0.5f) * 600;
                if (!of[i] && x > box[0] && z > box[1] && x < box[2] && z < box[3])
                    of[i] = street, gone++;
            }
            if (gone)
                Log("open cells of no room under a hill: %d", gone);
        }
        g_graph = rooms;
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("open fault rooms");
    }
}

/* does the way from a to b go through a box */
static int Crosses(const float *a, const float *b, const float *lo, const float *hi)
{
    float t0 = 0, t1 = 1;
    int i;
    for (i = 0; i < 3; i++)
    {
        float d = b[i] - a[i], s, e;
        if (fabsf(d) < 1e-4f)
        {
            if (a[i] < lo[i] || a[i] > hi[i])
                return 0;
            continue;
        }
        s = (lo[i] - a[i]) / d;
        e = (hi[i] - a[i]) / d;
        t0 = max(t0, min(s, e));
        t1 = min(t1, max(s, e));
        if (t0 > t1)
            return 0;
    }
    return 1;
}

/* The street is next to every house of a town, and a view along the ground has the neighbours of a room drawn whole (eck_camera.c): shelves, tables and rugs of twenty houses, nearly half of all
 * that was drawn (SEEN, counted: 1714 things in a street, 912 without them). From here on a house is what one sees of it from outside: its walls to the street and its roof belong to the street */
#define HOUSE_FAR 4500.0f
static int HouseFar(BYTE *rooms, int i, const float *eye)
{
    const short *span = g_span[i];
    float half = (float)((int)U32AT(rooms, ACROSS) / 2), deep = (float)((int)U32AT(rooms, DOWN) / 2);
    float x = max(max((span[0] - half) * 600 - eye[0], eye[0] - (span[2] + 1 - half) * 600), 0), z = max(max((span[1] - deep) * 600 - eye[2], eye[2] - (span[3] + 1 - deep) * 600), 0);
    return x * x + z * z > HOUSE_FAR * HOUSE_FAR;
}

/* once a frame, after the game's own reckoning (it keeps lists of what is seen): all that lies under the sky is seen, and the roof is off the house he is in */
void OpenRooms(BYTE *rooms)
{
    int n, i, k, above, column, row;
    BYTE *room, *look, *view;
    float him[3], eye[3];
    /* (while a level is taken away the player goes first, its roofs next, and one more picture of it is made) */
    if (!g_whole || !rooms || rooms != g_graph || !PTRAT(GAME(PLAYER), 0))
        return;
    __try
    {
        n = (int)U32AT(rooms, ROOMS);
        room = PTRAT(rooms, ROOM_LIST);
        above = CameraView() == VIEW_GAME;
        view = PTRAT(GAME(VIEW), 0);
        view = view ? PTRAT(view, 0x1C0) : NULL;
        if (view)
            memcpy(eye, view + 0x64, 12);
        for (i = 0; room && i < n && i < MOST_ROOMS; i++, room += ROOM_SIZE)
        {
            BYTE *part = PTRAT(room, PART);
            if (!g_sky[i])
            {
                if (!above && view && part && U32AT(room, TO_SHOW) != 2 && HouseFar(rooms, i, eye))
                    U32AT(part, PART_SHOWN) = 0;
                continue;
            }
            U32AT(room, SHOWN) = U32AT(room, TO_SHOW) = 2;
            if (part)
                U32AT(part, PART_SHOWN) = 1;
        }
        look = PTRAT(GAME(LOOKED_AT), 0);
        look = look ? PTRAT(look, 0x50) : NULL;
        look = look ? PTRAT(look, 0x1D8) : NULL;
        if (!look)
            return;
        memcpy(him, look + 0x64, 12);
        /* (what the game looks at comes after him, slowly, up a slope: it is still under the hill when he stands on it) */
        {
            const float *feet = (const float *)(PTRAT(GAME(PLAYER), 0) + 0xADC);
            if (fabsf(feet[0] - him[0]) + fabsf(feet[2] - him[2]) < 300)
                him[1] = max(him[1], feet[1]);
        }
        column = (int)floorf(him[0] / 600) + (int)U32AT(rooms, ACROSS) / 2;
        row = (int)floorf(him[2] / 600) + (int)U32AT(rooms, DOWN) / 2;
        for (i = 0; i < g_roof_count; i++)
        {
            Roof *r = &g_roofs[i];
            int off = 0;
            if (!r->node)
                continue;
            for (k = 0; above && k < r->count && !off; k++)
                off = r->cell[k][0] == column && r->cell[k][1] == row;
            if (off && OnTop(r, him[1]))
                off = 0;
            if (above && !r->count && view)
            {
                float chest[3] = {him[0], him[1] + 100, him[2]};
                off = Crosses(eye, chest, r->lo, r->hi);
            }
            U32AT(r->node, FADING) = off ? U32AT(r->node, FADING) | 1 : U32AT(r->node, FADING) & ~1u;
        }
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        g_graph = NULL;
        Log("open fault frame");
    }
}

static char RoomsSeen(BYTE *rooms, char *settled)
{
    char done;
    while (!g_seen)
        Sleep(0);
    done = g_seen(rooms, settled);
    OpenRooms(rooms);
    return done;
}

static int Load(const wchar_t *dir)
{
    static char line[4096];
    wchar_t path[MAX_PATH];
    FILE *f;
    _snwprintf_s(path, MAX_PATH, _TRUNCATE, L"%s\\eck_open.txt", dir);
    if (_wfopen_s(&f, path, L"rb") || !f)
        return 0;
    if (!fgets(line, sizeof line, f) || strncmp(line, "eck-open 2", 10))
    {
        Log("open off file=not-ours-or-newer");
        fclose(f);
        return 0;
    }
    g_roofs = (Roof *)calloc(MOST_ROOFS, sizeof(Roof));
    while (fgets(line, sizeof line, f))
    {
        Roof *r;
        int at = 0, c, w, used;
        if (g_count < MOST && sscanf_s(line, "open %16s", g_open[g_count], (unsigned)sizeof g_open[0]) == 1)
        {
            g_count++;
            continue;
        }
        if (!g_roofs || g_roof_count >= MOST_ROOFS)
            continue;
        r = &g_roofs[g_roof_count];
        if (sscanf_s(line, "roof %16s %16s %f %f %f %f %f %f%n", r->level, (unsigned)sizeof r->level, r->name, (unsigned)sizeof r->name, &r->lo[0], &r->lo[1], &r->lo[2], &r->hi[0], &r->hi[1], &r->hi[2], &at) != 8)
            continue;
        while (r->count < CELLS && sscanf_s(line + at, " %d,%d%n", &c, &w, &used) == 2)
        {
            r->cell[r->count][0] = (short)c;
            r->cell[r->count++][1] = (short)w;
            at += used;
        }
        sscanf_s(line + at, " over %f", &r->over);
        g_roof_count++;
    }
    fclose(f);
    return g_count;
}

void OpenStart(BYTE *image, const wchar_t *dir)
{
    if (!Load(dir) || !PlacesRight(image, Places, sizeof Places / sizeof Places[0], "open"))
        return;
    g_build = (BuildFn)Detour(0x148790, 12, (void *)LevelBuilt);
    g_read = (ReadFn)Detour(0x17FEA0, 9, (void *)LevelRead);
    g_ready = g_build && g_read;
    if (PlacesRight(image, Between, 1, "open"))
        g_between = (BetweenFn)Detour(0x143290, 8, (void *)SameRoom);
    Log("open on levels=%d roofs=%d ok=%d", g_count, g_roof_count, g_ready);
}

/* after the views have looked at the game: when they lead the same function away, they ask OpenRooms */
void OpenLate(BYTE *image)
{
    if (g_ready && !CameraReady() && PlacesRight(image, Seen, 1, "open"))
        g_seen = (SeenFn)Detour(0x143C20, 5, (void *)RoomsSeen);
}
