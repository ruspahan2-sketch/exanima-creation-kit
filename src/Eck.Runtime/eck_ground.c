/*
 * The ground of a level (0.9.70): a fault of the game's own put right, and nobody left inside of it.
 *
 * The game bakes a page of pictures for every cell of its terrain the player comes near (FUN_1001b7f50, FUN_1001aed20). Now and then the first cell of a block (48 x 48 m) is baked before all of its
 * pictures have been read, and stays bright yellow as long as the level lasts. Some seconds after a block has come near its pages are asked for once more, by the game's own flag: the update of the
 * terrain passes the flag 0x20 of a block on to its cells, and they are baked again, one or two in a frame, into the same pages.
 *
 * Seen: the start room painted with six materials was yellow in one corner in 5 runs of 9; with this in none (research/evidence/ground_report.md).
 *
 * A save holds the whole file of every level he has been in, and nothing of its ground, which lies in a file beside it. When the ground has been raised since (a mod that has come anew), whoever was
 * saved there is inside of it, and nothing holds him from within: he falls for a hundred metres and dies, and after every way back to the save again. So before the first step of a level whoever is
 * inside the ground is put upon it (0.9.71). What the kit's test copy goes on from has the ground of its save anyway (LevelGrounds.cs). Things are left alone: in the game's own levels some lie
 * under the ground, in cellars and by themselves.
 */
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <math.h>
#include <stdio.h>
#include <string.h>
#include "eck_net.h"
#include "eck_turns.h"
#include "eck_ground.h"

#define TERRAIN 0x1C30          /* of a scene */
#define TIME_NOW 0x4997D0
/* of the terrain */
#define BLOCKS 0x70
#define BLOCK_LIST 0x78
#define ACROSS 0x170            /* how many blocks lie side by side, and how many behind one another: the middle of them all is the middle of the level */
#define BEHIND 0x174
#define BLOCK 4800.0f
/* the flags of a block */
#define SHOWN 0x80
#define PAGES_ANEW 0x20
#define NEAR_BY 0x20000         /* a cell of it is near enough to have a page */

static const Site Places[] = {
    {"TerrainUpdate", 0x1B7F50, 24, "53 57 56 41 54 41 55 41 56 41 57 48 8D 64 24 E0 49 89 CE 48 89 D3 41 B7"},
    {"TerrainPages", 0x1B6AA0, 24, "53 57 56 41 54 41 55 41 56 41 57 48 8D 64 24 A0 66 0F 7F 74 24 40 66 44"},
};
static const Site Heights[] = {
    {"TerrainHeight", 0x1B5370, 24, "53 57 56 41 54 41 55 41 56 41 57 48 8D 64 24 B0 66 0F 7F 74 24 30 66 44"},
    {"Lift", 0x87870, 24, "53 57 56 48 8D 64 24 E0 48 89 CB 81 4B 08 00 04 00 00 C7 83 48 03 00 00"},
    {"Lay", 0x878D0, 24, "53 57 56 48 8D 64 24 E0 48 89 CB 81 63 08 FF FB FF FF 8B 83 30 04 00 00"},
    {"Drop", 0x877E0, 24, "57 56 31 D2 4C 8B 81 E8 00 00 00 E9 74 00 00 00 49 8B 88 A0 01 00 00 48"},
    {"Wake", 0x8ADE0, 24, "53 57 56 41 54 48 8D 64 24 D8 48 89 CB 89 D6 80 BB 40 04 00 00 00 74 14"},
    {"HeightQuery", 0x150880, 24, "55 48 89 E5 48 8D A4 24 A0 FE FF FF 48 89 9D D8 FE FF FF 48 89 BD E0 FE"},
    {"AtRest", 0x171CB0, 24, "53 48 8D 64 24 E0 48 89 CB C7 83 F4 0D 00 00 00 00 00 00 8B 83 B0 0E 00"},
    {"Stance", 0x1760F0, 24, "53 57 56 41 54 41 55 41 56 41 57 48 8D A4 24 50 FE FF FF 66 0F 7F B4 24"},
};

static const Site Pages[] = {
    {"TerrainPools", 0x1B5530, 24, "53 57 56 41 54 48 8D 64 24 D8 48 89 CB 48 C7 44 24 20 BD 00 00 00 48 8D"},
    {"TerrainPage", 0x1AA580, 24, "53 56 48 8D 64 24 B8 48 89 CB 48 63 C2 8B 35 AD D7 11 00 89 C1 D3 E6 89"},
    {"ListLength", 0xB8E0, 24, "55 48 89 E5 48 8D A4 24 70 FF FF FF 48 89 5D 98 48 89 7D A0 48 89 75 A8"},
};

/* The game draws a cell of its ground only when it has a page of pictures. Cells within 44.4 m of a place 10 m before the camera ask for one (189 at most), and there are 21 fine pages and 43 coarse ones:
   enough for its own camera, which hangs 20 m over him. A view along the ground sees many more cells, and those without a page are holes in it. As long as such a view is looked through, coarse pages of
   ours — made by the game's own function — are put among its free ones, a few in a frame, till all who ask can have one. With another level its lists begin anew without them */
#define FREE_COUNT 0x198        /* the free coarse pages: how many, the list */
#define FREE_LIST 0x1A0
#define FREE_KIND 0x326FB0      /* the kind of that list, for the function that makes it longer */
#define THEIRS 43
#define OURS 125
typedef struct { int size; DWORD colour, lean, gloss, high; } Page;
static Page g_ours[OURS];
static int g_made, g_given, g_pages_ready;
static BYTE *g_given_to;
static DWORD g_given_in, g_seen_far;

void GroundSeenFar(void) { g_seen_far = GetTickCount() | 1; }

static void MorePages(BYTE *terrain, DWORD level)
{
    Page **list = (Page **)PTRAT(terrain, FREE_LIST);
    int n = (int)U32AT(terrain, FREE_COUNT), i;
    if (!list || !g_seen_far || Elapsed(GetTickCount(), g_seen_far) > 1000)
        return;
    if (terrain != g_given_to || level != g_given_in)
    {
        __int64 length = THEIRS + OURS;
        /* (while the level is still being put together, or if one of ours were still there. When none is free the first place of the list still tells of the one that lay there) */
        if (n < 0 || n > THEIRS || !list[0] || list[0]->size < 0 || list[0]->size > 6)
            return;
        for (i = 0; i < n; i++)
            if (list[i] >= g_ours && list[i] < g_ours + OURS)
                return;
        if (*((__int64 *)list - 1) + 1 < length)
            ((void (*)(void *, void *, __int64, __int64 *))GAME(0xB8E0))(terrain + FREE_LIST, GAME(FREE_KIND), 1, &length);
        g_given_to = terrain;
        g_given_in = level;
        g_given = 0;
        return;
    }
    for (i = 0; i < 5 && g_given < OURS; i++)
    {
        Page *page = &g_ours[g_given];
        if (g_given >= g_made)
        {
            /* (as large as the game's own coarse ones) */
            const Page *own = g_made ? g_ours : list[0];
            if (!own || own->size < 0 || own->size > 6)
                return;
            ((void (*)(Page *, int))GAME(0x1AA580))(page, own->size);
            g_made++;
        }
        n = (int)U32AT(terrain, FREE_COUNT);
        if (n < 0 || n >= THEIRS + OURS)
            return;
        list[n] = page;
        U32AT(terrain, FREE_COUNT) = (DWORD)n + 1;
        if (++g_given == OURS)
            Log("ground pages for a far view: %d of %d dots more", OURS, 32 << page->size);
    }
}

/* Some brushes of the game's palettes («Surf», «Beach Flat» and those that ask them) choose by a second number of every vertex, out of a table of 244 x 241 the game sets aside and never fills: what lay in
   that memory before decides, and where it is no number at all the ground stays black (the island, level_design_report.md §3). Nought is what it must have meant to be */
#define SECOND_TABLE 0x52D6B0
static const Site Noise[] = {{"TerrainNoise", 0x1AE3E0, 24, "48 8D 64 24 C8 48 83 3D 83 F2 37 00 00 74 09 FF 15 7B F2 37 00 0F 1F 00"}};
static void (*g_noise)(void);
static void OnNoise(void)
{
    g_noise();
    if (PTRAT(GAME(SECOND_TABLE), 0))
        memset(PTRAT(GAME(SECOND_TABLE), 0), 0, 0x396E0);
}

#define MOST 512
/* the blocks that have come near, since when, and how often their pages were asked for again */
static struct { BYTE *block; DWORD since; int asked; } g_near[MOST];
static BYTE *g_terrain;
static int g_told;

/* The scattered light of a level is reckoned when it has begun, by tiles of 48 x 48 m, and none of it is given before all are done (FUN_1001f4250): on the island that is three or four seconds with black shades.
   Till then the picture is dark (eck_play.c lays it over all): one hears the sea first. It goes in half a second */
#define LIGHT 0x56B280          /* what keeps those tiles: +0x68 how many, +0x70 the list; the first number of a tile: 2 — it is reckoned, 4 — it has a volume */
#define LONGEST 9000            /* no longer than this, whatever happens, ms */
static volatile float g_dark;
float GroundDark(void) { return g_dark; }

static void WaitForLight(DWORD level, DWORD now)
{
    static DWORD seen, since, last;
    static int waits;
    float dark = g_dark;
    BYTE *light = PTRAT(GAME(LIGHT), 0), **tiles = light ? (BYTE **)PTRAT(light, 0x70) : NULL;
    int left = 0, n = tiles ? min((int)U32AT(light, 0x68), 1024) : 0, i;
    DWORD passed = min(now - last, 100);
    for (i = 0; i < n; i++)
        left += tiles[i] && !(U32AT(tiles[i], 0) & 2);
    last = now;
    if (level != seen)
    {
        seen = level;
        since = now;
        waits = left > 0;
        dark = waits ? 1.0f : 0;
    }
    if (waits && (left <= 0 || now - since > LONGEST))
    {
        waits = 0;
        Log("ground light ready after %lu ms", now - since);
    }
    g_dark = waits ? dark : max(0, dark - passed / 500.0f);
}

/* the update of the game does this work in the main thread, once a frame: so does this */
static char Frame(void *data)
{
    __try
    {
        BYTE *player = PTRAT(GAME(PLAYER), 0), *scene = player ? SceneOf(player) : NULL, *terrain = scene ? PTRAT(scene, TERRAIN) : NULL;
        DWORD now = U32AT(GAME(TIME_NOW), 0);
        if (terrain != g_terrain)
        {
            g_terrain = terrain;
            memset(g_near, 0, sizeof g_near);
        }
        if (terrain && *(volatile DWORD *)GAME(IN_LEVEL))
        {
            int i, n = (int)U32AT(terrain, BLOCKS);
            BYTE **list = (BYTE **)PTRAT(terrain, BLOCK_LIST);
            if (g_pages_ready)
            {
                MorePages(terrain, LevelNow(scene));
                WaitForLight(LevelNow(scene), now);
            }
            for (i = 0; list && i < n && i < MOST; i++)
            {
                BYTE *block = list[i];
                DWORD flags = block ? U32AT(block, 0) : 0;
                if ((flags & (SHOWN | NEAR_BY)) != (SHOWN | NEAR_BY))
                    continue;
                if (g_near[i].block != block)
                {
                    g_near[i].block = block;
                    g_near[i].since = now;
                    g_near[i].asked = 0;
                }
                /* soon, and twice more for a slow disk */
                if (g_near[i].asked < 3 && now - g_near[i].since > (g_near[i].asked == 0 ? 500u : g_near[i].asked == 1 ? 2500u : 9000u))
                {
                    g_near[i].asked++;
                    U32AT(block, 0) = flags | PAGES_ANEW;
                    if (!g_told++)
                        Log("ground pages again blocks=%d", n);
                }
            }
        }
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("ground fault");
        return 0;
    }
    ((QueueFn)GAME(0x1A890))(GAME(MAIN_QUEUE), Frame, data);
    return 0;
}

/* ------------------------------------------------------------------ nobody inside of the ground (all in the world's thread, before a step) */

/* how high the ground is there; 0 — there is none, or a hole in it */
static int High(BYTE *terrain, float x, float z, float *height)
{
    int w = (int)U32AT(terrain, ACROSS), d = (int)U32AT(terrain, BEHIND);
    float at[3], a = w * 0.5f + x / BLOCK, b = d * 0.5f + z / BLOCK;
    if (!(a >= 0 && a < w && b >= 0 && b < d))
        return 0;
    at[0] = x;
    at[1] = 0;
    at[2] = z;
    return ((char (*)(BYTE *, const float *, float *))GAME(0x1B5370))(terrain, at, height);
}

void GroundHalf(float half[2])
{
    BYTE *player = PTRAT(GAME(PLAYER), 0), *scene = player ? SceneOf(player) : NULL, *terrain = scene ? PTRAT(scene, TERRAIN) : NULL;
    half[0] = terrain ? (int)U32AT(terrain, ACROSS) * BLOCK / 2 : 0;
    half[1] = terrain ? (int)U32AT(terrain, BEHIND) * BLOCK / 2 : 0;
}

/* where the part of the level a body is in lies in the world; NULL — it is in none */
static const float *ShiftOf(const BYTE *body)
{
    const BYTE *node = PTRAT(body, 0x18), *above = node ? PTRAT(node, 0x130) : NULL;
    return above ? (const float *)(above + 0x64) : NULL;
}

/* how deep a body is in the ground, by the balls it is made of for the physics: its lowest point and its highest one (below 0 — that is above the ground); 0 — no ground at its place */
static int Deep(BYTE *terrain, const BYTE *body, float *lowest, float *highest)
{
    const float *rows = (const float *)(body + 0x2A0), *place = (const float *)(body + 0x2C4), *ball = (const float *)PTRAT(body, 0x310), *shift = ShiftOf(body);
    int n = (int)U32AT(body, 0x30C), i, k;
    float at[3], high;
    if (!shift || !ball || n <= 0 || n > 10000)
        return 0;
    *lowest = -1e9f;
    *highest = 1e9f;
    for (i = 0; i < n; i++, ball += 4)
    {
        Turned(ball, rows, at);
        for (k = 0; k < 3; k++)
            at[k] += place[k] + shift[k];
        if (!High(terrain, at[0], at[2], &high))
            return 0;
        *lowest = max(*lowest, high - at[1] + ball[3]);
        *highest = min(*highest, high - at[1] - ball[3]);
    }
    return 1;
}

/* how high the lowest point of somebody is */
static float Lowest(const BYTE *who)
{
    const float *shift = ShiftOf(who);
    int n = (int)U32AT(who, 0x910), i, k;
    float best = 1e9f, at[3];
    for (i = 0; i < n && i < 64; i++)
    {
        const BYTE *body = PTRAT(PTRAT(who, 0x918), i * 8);
        const float *ball = (const float *)PTRAT(body, 0x310);
        for (k = ball ? (int)U32AT(body, 0x30C) : 0; k > 0 && k <= 10000; k--, ball += 4)
        {
            Turned(ball, (const float *)(body + 0x2A0), at);
            best = min(best, at[1] + F32AT(body, 0x2C8) - ball[3]);
        }
    }
    return best + (shift ? shift[1] : 0);
}

/* 1 — there is something to stand on under him, a cellar's floor: the game's own query of what is built and what stands there. It asks the world that is being stepped: there is none yet, or still the one of the
   level before, which is gone (0.9.78: an exception as a story went on in a later level) */
static int Beneath(const float from[3], float far_, BYTE *world, float *high)
{
    static const float down[3] = {0, -1, 0};
    BYTE **now = &PTRAT(GAME(0x49B940), 0), *was = *now;
    float out[3];
    int there;
    *now = world;
    there = ((char (*)(const float *, const float *, float, float, float *))GAME(0x150880))(from, down, far_, 5, out);
    *now = was;
    if (there && high)
        *high = out[1];
    return there;
}

static int Floored(const BYTE *who, BYTE *world)
{
    const float *shift = ShiftOf(who);
    float from[3];
    int k;
    for (k = 0; k < 3; k++)
        from[k] = F32AT(who, 0x2C4 + k * 4) + shift[k];
    return Beneath(from, 1000, world, NULL);
}

/* a body and what is of one piece with it, as it is and as much higher */
static void Raise(BYTE *body, float up, int depth)
{
    int n = (int)U32AT(body, 0x430), i;
    for (i = 0; i < 4; i++)
    {
        F32AT(body, 0xF4 + i * 12) += up;
        F32AT(body, 0x124 + i * 12) += up;
        F32AT(body, 0x154 + i * 12) += up;
    }
    F32AT(body, 0x2C8) += up;
    for (i = 0; i < n && depth < 24; i++)
        Raise(PTRAT(PTRAT(body, 0x438), i * 8), up, depth + 1);
}

/* it is so much higher at once: its touches are forgotten, as when the game itself puts somebody elsewhere (FUN_100254660), and it wakes */
static void Lift(BYTE *body, float up)
{
    BYTE *root = PTRAT(body, 0x420) ? PTRAT(body, 0x420) : body, *world = PTRAT(root, 0x4D0);
    ((void (*)(BYTE *))GAME(0x87870))(root);
    Raise(root, up, 0);
    if (world)
        ((void (*)(BYTE *))GAME(0x877E0))(world);
    ((void (*)(BYTE *))GAME(0x878D0))(root);
    ((void (*)(BYTE *, int))GAME(0x8ADE0))(root, 60);
}

/* Somebody whose hips are in the ground whole, with nothing under him: he comes up as he stands or lies, with what is in his hands. (Out of a metre of ground the game lifts one who stands by itself;
   those of the game's levels have a foot in it now and then; and who is in a cellar has its floor) */
static int Person(BYTE *terrain, BYTE *world, BYTE *who)
{
    static const int held[] = {0xE88, 0xE90, 0xBF8};
    int n = (int)U32AT(who, 0x910), i;
    float up = 0, lowest, highest, was[3];
    if (NetLed(who) || !Deep(terrain, who, &lowest, &highest) || highest < 0 || Floored(who, world))
        return 0;
    for (i = 0; i < n && i < 64; i++)
        if (Deep(terrain, PTRAT(PTRAT(who, 0x918), i * 8), &lowest, &highest))
            up = max(up, lowest);
    Log("ground lifts one at %.0f %.0f %.0f by %.0f state %X", F32AT(who, 0x2C4), F32AT(who, 0x2C8), F32AT(who, 0x2CC), up, U32AT(who, 0xDF4));
    for (i = 0; i < 3; i++)
        was[i] = PTRAT(who, held[i]) ? F32AT(PTRAT(who, held[i]), 0x2C8) : 0;
    Lift(PTRAT(who, 0x580), up);
    for (i = 0; i < 3; i++)
    {
        BYTE *thing = PTRAT(who, held[i]);
        if (thing && PTRAT(thing, 0x580) == who && F32AT(thing, 0x2C8) == was[i])
            Lift(thing, up);
    }
    /* where he stands, and the same in the matrix of the whole of him */
    F32AT(who, 0xAE0) += up;
    F32AT(who, 0xA18) += up;
    return 1;
}

/* as the game has one come into sight (FUN_1000b0f90): he does nothing, his balance and his stance are those of one who stands, and so his body is put onto the floor */
static void Anew(BYTE *world, BYTE *who, const float at[3])
{
    BYTE **now = &PTRAT(GAME(0x49B940), 0), *was = *now;
    *now = world;
    ((void (*)(BYTE *))GAME(0x171CB0))(who);
    ((void (*)(BYTE *, float, char))GAME(0x1760F0))(who, 0, 1);
    StandThere(who, at);
    *now = was;
}

/* One who walks while nobody sees him goes without his body: that comes when he is seen, onto the floor he has got to. But a save (and a level one has left) holds him at the place he has come to, at the height
   his body was left at: in a crypt with a pit a metre and a half under its floor, or over it. The physics then tore his hands from what they held and said so on the screen, «Excessive constraint delta» (the user's
   point 87), and he lay on the floor; or he hung in the air till the player came. And whoever was in the midst of a step comes back with his hips twice as high as they are (SEEN: a skeleton a metre over the floor).
   So before the first step he is put onto what is under him there, and where nothing is near, onto the floor of the map the game's walkers go by. (Those of a level that begins stand within 18 cm of it: they stay
   where they have been put) */
static int Astray(BYTE *scene, BYTE *world, BYTE *who)
{
    float at[3], from[3];
    if (U32AT(who, 0xDF4) > 1 || who == PTRAT(GAME(PLAYER), 0) || NetLed(who) || !ShiftOf(who))
        return 0;
    memcpy(at, who + 0xADC, 12);
    memcpy(from, at, 12);
    from[1] += 60;
    if ((!Beneath(from, 90, world, &at[1]) && !FloorThere(scene, at)) || (fabsf(at[1] - F32AT(who, 0xAE0)) < 25 && Lowest(who) - at[1] < 35))
        return 0;
    Anew(world, who, at);
    return 1;
}

/* somebody else's feet within so much of a place */
static int Crowded(BYTE **all, int n, const BYTE *who, const float at[3], float around)
{
    int i;
    for (i = 0; i < n; i++)
        if (all[i] && all[i] != who && PTRAT(all[i], 0) == GAME(0x31B4C8))
        {
            float x = F32AT(all[i], 0xADC) - at[0], z = F32AT(all[i], 0xAE4) - at[2];
            if (x * x + z * z < around * around && fabsf(F32AT(all[i], 0xAE0) - at[1]) < 150)
                return 1;
        }
    return 0;
}

/* Two who walk unseen go through one another and may come to the same place; a save has both there, and two bodies in one another are torn apart by the physics. One of them steps aside */
static int Apart(BYTE *scene, BYTE *world, BYTE **all, int n, BYTE *who)
{
    const float *from = (const float *)(who + 0xADC);
    float at[3];
    int i;
    if (U32AT(who, 0xDF4) > 1 || who == PTRAT(GAME(PLAYER), 0) || NetLed(who) || !Crowded(all, n, who, from, 45))
        return 0;
    for (i = 0; i < 16; i++)
        if (AsideThere(scene, from, cosf(i * 0.785398f), sinf(i * 0.785398f), i < 8 ? 90.0f : 150.0f, at) && !Crowded(all, n, who, at, 75))
        {
            Anew(world, who, at);
            return 1;
        }
    return 0;
}

/* whom the world steps: one is in its list while he is still being made (SEEN: «New», without a body and a mind), and while he waits for his clothes; he has no place among those who are stepped then */
static int Whole(const BYTE *who)
{
    return who && PTRAT(who, 0) == GAME(0x31B4C8) && (U32AT(who, 0xC) & 0x62000) == 0x62000 && (int)U32AT(who, 0x910) > 0 && PTRAT(who, 0x918) && PTRAT(who, 0x9B0) && PTRAT(who, 0xD40) && PTRAT(who, 0x1000)
        && PTRAT(who, 0x580) && PTRAT(PTRAT(who, 0x580), 0x4D0);
}

/* everybody the world of the level steps, before his first step: some are there with the level, others come one after another for some seconds (nobody is in the lists of its zones yet). Those in the ground
   once more when the pictures that lift it a little have been read */
static char Before(void *data)
{
    static DWORD level;
    static int steps, seen, faults;
    static BYTE *known[1024];
    __try
    {
        BYTE *player = PTRAT(GAME(PLAYER), 0), *scene = player ? SceneOf(player) : NULL, *terrain = scene ? PTRAT(scene, TERRAIN) : NULL;
        DWORD now = LevelNow(scene);
        if (now != level)
        {
            level = now;
            steps = seen = 0;
        }
        if (level && PTRAT(player, 0x4D0))
        {
            BYTE *world = PTRAT(PTRAT(player, 0x4D0), 0xE0), **all = world ? (BYTE **)PTRAT(world, 0x110) : NULL;
            int n = all ? min((int)U32AT(world, 0x10C), 1024) : 0, was = seen, i, k, lifted = 0, put = 0, apart = 0;
            steps += steps <= 100;
            for (i = 0; i < n && seen < 1024; i++)
                if (Whole(all[i]))
                {
                    for (k = 0; k < seen && known[k] != all[i]; k++)
                        ;
                    if (k < seen)
                        continue;
                    known[seen++] = all[i];
                    if (Astray(scene, world, all[i]))
                        put++;
                    else if (terrain)
                        lifted += Person(terrain, world, all[i]);
                }
            for (k = was; k < seen; k++)
                apart += Apart(scene, world, all, n, known[k]);
            for (i = 0; terrain && steps == 100 && i < n; i++)
                if (Whole(all[i]))
                    lifted += Person(terrain, world, all[i]);
            if (lifted || put || apart)
                Log("ground lifted %d of %d, put on their floors %d, stepped aside %d", lifted, n, put, apart);
        }
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        /* (whoever it was is among the known now: the others are still looked at) */
        Log("ground fault inside");
        if (++faults == 5)
            return 0;
    }
    ((QueueFn)GAME(0x1A890))(GAME(SIM_QUEUE), Before, data);
    return 0;
}

/* called once from the module's thread */
void GroundStart(BYTE *image)
{
    if (!PlacesRight(image, Places, sizeof Places / sizeof Places[0], "ground") || !QueuesReady())
        return;
    g_pages_ready = PlacesRight(image, Pages, sizeof Pages / sizeof Pages[0], "ground");
    /* (made once, with the first ground of a run) */
    if (PlacesRight(image, Noise, 1, "ground") && !*(volatile BYTE *)GAME(0x569B40))
        g_noise = (void (*)(void))Detour(0x1AE3E0, 5, (void *)OnNoise);
    ((QueueFn)GAME(0x1A890))(GAME(MAIN_QUEUE), Frame, NULL);
    if (PlacesRight(image, Heights, sizeof Heights / sizeof Heights[0], "ground") && GamePlaces())
        ((QueueFn)GAME(0x1A890))(GAME(SIM_QUEUE), Before, NULL);
}
