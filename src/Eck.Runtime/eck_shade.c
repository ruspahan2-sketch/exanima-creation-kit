/*
 * The maps of shadows with less work (0.9.76, the user's points 70 and 75), in the views from behind and out of the eyes. The game's own view is left as it is.
 *
 * The sun. The game draws all that stands in the light of what the camera sees into the map with every picture: SEEN on the market of the island, 2800 calls, a fifth of a frame. Here what does not move
 * is drawn once, into a map of ours that goes 70 m round the camera whichever way it looks, a few hundred things with every picture; when it is whole it takes the place of the one before. It is made anew when he
 * has gone 5 m, when the sun has gone on, when something that had stood there moves. For every picture it is copied into the game's map, and what moves - people and what they wear, doors, things that have been
 * pushed - is drawn over it. What moves the game says itself (thing + 0xE4); what has lain still for a while is put into ours.
 *
 * The lamps. The game draws the map of a lamp anew whenever something moves in its light. That of one farther than 12 m is drawn with every other picture, farther than 25 m with every fourth; one that has
 * none yet at once.
 */
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <gl/GL.h>
#include <math.h>
#include <string.h>
#include "eck_game.h"
#include "eck_camera.h"
#include "eck_open.h"
#include "eck_shade.h"

#define VIEW_NOW 0x49C9E0       /* the view that is being drawn: +0x50 its camera (+0x40 its axes, +0x64 its place) */
/* of a scene: its parts, its lights; 1 - the map of the sun goes by what the camera sees */
#define PARTS_LAST 0x3C4
#define PARTS 0x3C8
#define PART_SHOWN 0x318
#define LIGHTS 0x1C10
#define LIGHT_LIST 0x1C18
#define BY_VIEW 0x1DC8
/* of a light: its place, its kind (2 - the sun, 3 - a lamp), its map */
#define PLACE 0x64
#define KIND 0x260
#define MAP 0x2C0
/* of a map: its light, the sides that are to be drawn anew, those that are used; of the sun's: the scene, its size in dots, what turns a place of the level into one of the light's, both and the lens; the frame buffer (+8 its
   number), the picture (+0x58), its middle as the light sees it, how far it goes to the sides, to the light and from it; what it sees; how far the depths are shifted */
#define MAP_LIGHT 0x8
#define ANEW 0x10
#define USED 0x14
#define MAP_DOTS 0x78
#define MAP_TURN 0xC4
#define MAP_ALL 0x130
#define MAP_FRAME 0x188
#define MAP_PICTURE 0x190
#define MAP_MIDDLE 0x1A0
#define MAP_WIDE 0x1AC
#define MAP_BEFORE 0x1B0
#define MAP_BEHIND 0x1B4
#define MAP_SEES 0x1D8
#define MAP_SHIFT 0x1E4
/* of a thing: its flags (0x10000 - it throws a shadow), its middle and radius in the level, where it stands, its pieces, 1 - it has moved, its part of the scene */
#define THING_FLAGS 0xC
#define MIDDLE 0x20
#define WAY 0xA0
#define CHANGED 0xE4
#define PART_OF 0x130
#define PIECES_LAST 0x1C8
#define PIECES 0x1D0
#define TWO_SIDES 0x204
/* the game's programs for a map: what is solid, what has holes: +4 where the matrix goes */
#define SOLID 0x49C270
#define HOLES 0x49C280
#define TURNED 0x2AEA00         /* which sides of a surface are left out now */
#define ARRAYS_ON 0x49B510

typedef ptrdiff_t GLsizeiptr;
#define GL_FRAMEBUFFER 0x8D40
#define GL_DEPTH_ATTACHMENT 0x8D00
#define GL_CLAMP_TO_EDGE 0x812F
#define TABLE(F) \
    F(void, Clear, 0x498630, (GLbitfield)) F(void, Scissor, 0x498620, (GLint, GLint, GLsizei, GLsizei)) F(void, Enable, 0x498750, (GLenum)) F(void, Disable, 0x498760, (GLenum)) F(void, CullFace, 0x498700, (GLenum)) \
    F(void, PolygonOffset, 0x498930, (GLfloat, GLfloat)) F(void, UniformMatrix4fv, 0x498FB0, (GLint, GLsizei, GLboolean, const GLfloat *)) F(void, BindFramebuffer, 0x499090, (GLenum, GLuint)) \
    F(void, GenFramebuffers, 0x4990B0, (GLsizei, GLuint *)) F(void, FramebufferTexture2D, 0x4990E0, (GLenum, GLenum, GLenum, GLuint, GLint)) F(void, DrawBuffer, 0x4987B0, (GLenum)) F(void, ReadBuffer, 0x4987C0, (GLenum)) \
    F(void, GenTextures, 0x4989C0, (GLsizei, GLuint *)) F(void, BindTexture, 0x4989A0, (GLenum, GLuint)) F(void, TexParameteri, 0x4986E0, (GLenum, GLenum, GLint)) F(void, GetIntegerv, 0x4987F0, (GLenum, GLint *)) \
    F(void, TexImage2D, 0x4986B0, (GLenum, GLint, GLint, GLsizei, GLsizei, GLint, GLenum, GLenum, const void *)) F(GLenum, CheckFramebufferStatus, 0x4990C0, (GLenum)) F(GLenum, GetError, 0x498810, (void))
#define DECLARE(type, name, at, args) typedef type(APIENTRY *name##Fn) args;
TABLE(DECLARE)
#define gl(name, at) (*(name##Fn *)GAME(at))
static void(APIENTRY *pCopyImageSubData)(GLuint, GLenum, GLint, GLint, GLint, GLint, GLuint, GLenum, GLint, GLint, GLint, GLint, GLsizei, GLsizei, GLsizei);

#define MOST 512
typedef void (*MapsFn)(BYTE *renderer);
typedef void (*SunFn)(BYTE *map, const float *way);
typedef char (*RegionFn)(BYTE *map);
typedef void (*CastFn)(BYTE *map);
typedef char (*InsideFn)(void *volume, const float *ball);
#define INSIDE 0x79E60
static volatile MapsFn g_maps;
static volatile SunFn g_sun;
static volatile RegionFn g_region;
static volatile CastFn g_cast;
static unsigned g_picture;              /* of the views' pictures */
static struct { BYTE *map; unsigned drawn; } g_lamps[MOST];

/* ------------------------------------------------------------------ the lamps */

static void Hold(BYTE *scene, const BYTE *camera, BYTE **held, DWORD *anew, int *count)
{
    int n = (int)U32AT(scene, LIGHTS), i;
    BYTE *list = PTRAT(scene, LIGHT_LIST);
    const float *eye = (const float *)(camera + 0x64);
    for (i = 0; list && i < n && i < MOST; i++)
    {
        BYTE *light = PTRAT(list, i * 8), *map = light ? PTRAT(light, MAP) : NULL;
        float x, y, z, away;
        unsigned every;
        if (!map || U32AT(light, KIND) == 2 || !(U32AT(map, ANEW) & U32AT(map, USED)))
            continue;
        x = F32AT(light, PLACE) - eye[0], y = F32AT(light, PLACE + 4) - eye[1], z = F32AT(light, PLACE + 8) - eye[2], away = x * x + y * y + z * z;
        every = away < 1200.0f * 1200 ? 1 : away < 2500.0f * 2500 ? 2 : 4;
        if (g_lamps[i].map == map && g_picture - g_lamps[i].drawn < every)
        {
            held[*count] = map;
            anew[(*count)++] = U32AT(map, ANEW);
            U32AT(map, ANEW) = 0;
            continue;
        }
        g_lamps[i].map = map;
        g_lamps[i].drawn = g_picture;
    }
}

/* ------------------------------------------------------------------ what moves */

#define MOVERS 512
#define RESTS 90                        /* so many pictures after its last move a thing stands */
static struct { BYTE *thing; unsigned moved, seen; } g_movers[MOVERS];
static int g_mover_count;
static BYTE g_maybe[0x10000];           /* whether one with this hash is among them */
static unsigned g_new;                  /* how many have begun to move since the last picture */
static int g_stale;                     /* one that stood in our map has moved */

static unsigned Hash(const BYTE *thing) { return (unsigned)(((ULONG_PTR)thing >> 4) * 0x9E3779B97F4A7C15ULL >> 48); }

/* every thing of the parts that are shown, once a picture, before it is known whether the camera sees it (eck_hide.c) */
void ShadeSees(BYTE *thing)
{
    unsigned h = Hash(thing);
    int moved = U32AT(thing, CHANGED) == 1, i;
    if (!moved && !g_maybe[h])
        return;
    if (g_maybe[h])
        for (i = 0; i < g_mover_count; i++)
            if (g_movers[i].thing == thing)
            {
                g_movers[i].seen = g_picture + 1;
                if (moved)
                    g_movers[i].moved = g_picture + 1;
                return;
            }
    if (!moved)
        return;
    g_new++;
    if (g_mover_count >= MOVERS || !(U32AT(thing, THING_FLAGS) & 0x10000))
        return;
    g_movers[g_mover_count].thing = thing;
    g_movers[g_mover_count].seen = g_movers[g_mover_count].moved = g_picture + 1;
    g_mover_count++;
    g_maybe[h] = 1;
    g_stale = 1;
}

static int Moves(const BYTE *thing)
{
    int i;
    if (g_maybe[Hash(thing)])
        for (i = 0; i < g_mover_count; i++)
            if (g_movers[i].thing == thing)
                return 1;
    return 0;
}

/* ------------------------------------------------------------------ the sun */

#define WIDE 7000.0f                    /* so far round the camera our map goes */
#define ASIDE 500.0f                    /* so far he may go before it is made anew */
#define PARTS_OF_IT 12                  /* with so many pictures */
typedef struct { GLuint picture, frame; int dots; float eye[3], way[3]; DWORD rooms; } Lay;
static Lay g_lays[2];
static int g_use = -1;                  /* the one that is whole */
static int g_making = -1;               /* the part of the other that comes next; -1 - it is not being made */
static ULONGLONG g_last;                /* when it was shown last */
static BYTE *g_of;                      /* the map it belongs to */
static int g_mode;                      /* what the game's function is asked for now: 0 - what it does itself, 1 - a part of ours, 2 - what moves */
static int g_whole_at_once;
static const Lay *g_lay;                /* by which the map is laid now */
static int g_can;                       /* 1 - yes, -1 - no */
static volatile LONG g_on = 1;          /* (a test turns it by hand: its place is in the log) */

static int Can(BYTE *map)
{
    PROC(WINAPI *of)(LPCSTR);
    HMODULE gl_;
    GLint bound = 0;
    int i, dots = (int)U32AT(map, MAP_DOTS);
    if (g_can && (g_can < 0 || g_lays[0].dots == dots))
        return g_can > 0;
    g_can = -1;
    if (dots != (int)U32AT(map, MAP_DOTS + 4) || dots < 64 || dots > 16384)
        return 0;
    if ((gl_ = GetModuleHandleW(L"opengl32.dll")) == NULL || (of = (PROC(WINAPI *)(LPCSTR))GetProcAddress(gl_, "wglGetProcAddress")) == NULL)
        return 0;
    *(PROC *)&pCopyImageSubData = of("glCopyImageSubData");
    if (!pCopyImageSubData)
    {
        Log("shade sun=every-time reason=old-opengl");
        return 0;
    }
    for (i = 0; i < 8 && gl(GetError, 0x498810)(); i++)
        ;
    gl(GetIntegerv, 0x4987F0)(GL_TEXTURE_BINDING_2D, &bound);
    for (i = 0; i < 2; i++)
    {
        Lay *l = &g_lays[i];
        if (!l->picture)
        {
            gl(GenTextures, 0x4989C0)(1, &l->picture);
            gl(GenFramebuffers, 0x4990B0)(1, &l->frame);
        }
        gl(BindTexture, 0x4989A0)(GL_TEXTURE_2D, l->picture);
        /* (as the game makes its own: FUN_10008dee0) */
        gl(TexImage2D, 0x4986B0)(GL_TEXTURE_2D, 0, 0x81A5, dots, dots, 0, GL_DEPTH_COMPONENT, GL_UNSIGNED_SHORT, NULL);
        gl(TexParameteri, 0x4986E0)(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, GL_NEAREST);
        gl(TexParameteri, 0x4986E0)(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, GL_NEAREST);
        gl(TexParameteri, 0x4986E0)(GL_TEXTURE_2D, GL_TEXTURE_WRAP_S, GL_CLAMP_TO_EDGE);
        gl(TexParameteri, 0x4986E0)(GL_TEXTURE_2D, GL_TEXTURE_WRAP_T, GL_CLAMP_TO_EDGE);
        gl(BindFramebuffer, 0x499090)(GL_FRAMEBUFFER, l->frame);
        gl(FramebufferTexture2D, 0x4990E0)(GL_FRAMEBUFFER, GL_DEPTH_ATTACHMENT, GL_TEXTURE_2D, l->picture, 0);
        gl(DrawBuffer, 0x4987B0)(GL_NONE);
        gl(ReadBuffer, 0x4987C0)(GL_NONE);
        if (gl(CheckFramebufferStatus, 0x4990C0)(GL_FRAMEBUFFER) != 0x8CD5)
        {
            Log("shade sun=every-time reason=frame");
            break;
        }
        l->dots = dots;
    }
    gl(BindTexture, 0x4989A0)(GL_TEXTURE_2D, (GLuint)bound);
    gl(BindFramebuffer, 0x499090)(GL_FRAMEBUFFER, U32AT(PTRAT(map, MAP_FRAME), 8));
    if (i < 2 || gl(GetError, 0x498810)())
        return 0;
    g_can = 1;
    g_use = g_making = -1;
    Log("shade sun=in-parts dots=%d turn=%p", dots, (void *)&g_on);
    return 1;
}

/* is the ball in the light that falls round the camera our map is laid for */
static int Within(const float *ball)
{
    float x = ball[0] - g_lay->eye[0], y = ball[1] - g_lay->eye[1], z = ball[2] - g_lay->eye[2], along = x * g_lay->way[0] + y * g_lay->way[1] + z * g_lay->way[2], aside = x * x + y * y + z * z - along * along, far_ = WIDE + ball[3];
    return aside < far_ * far_ && fabsf(along) < 8000 + ball[3];
}

/* in the place of two calls within FUN_10008eba0 that ask whether a part of the scene and a thing throw a shadow into what the camera sees */
static char PartCasts(void *volume, const float *ball)
{
    if (!g_mode)
        return ((InsideFn)GAME(INSIDE))(volume, ball);
    return g_mode == 1 && Within(ball);
}

static char Casts(void *volume, const float *ball)
{
    BYTE *thing = (BYTE *)ball - MIDDLE;
    if (!g_mode)
        return OpenCasts(thing, ball) && ((InsideFn)GAME(INSIDE))(volume, ball);
    return g_mode == 1 && (g_whole_at_once || (int)(Hash(thing) % PARTS_OF_IT) == g_making) && Within(ball) && OpenCasts(thing, ball) && !Moves(thing);
}

/* a thing into the map that is bound, as FUN_10008eba0 does it */
static void Throw(BYTE *thing, const BYTE *map)
{
    float all[16];
    int i, last = (int)U32AT(thing, PIECES_LAST);
    ((void (*)(char))GAME(0x8D240))((U32AT(thing, TWO_SIDES) & 0x800) != 0);
    ((void (*)(float *, const BYTE *, const BYTE *))GAME(0x18C70))(all, thing + WAY, map + MAP_ALL);
    gl(UniformMatrix4fv, 0x498FB0)((GLint)U32AT(GAME(SOLID), 4), 1, 0, all);
    for (i = 0; i <= last; i++)
    {
        BYTE *piece = PTRAT(PTRAT(thing, PIECES), i * 8);
        if (!piece || !piece[0x109])
            continue;
        if (piece[0x10A])
        {
            ((void (*)(DWORD))GAME(0x1F8FC0))(U32AT(GAME(HOLES), 0));
            ((void (*)(DWORD))GAME(0x6ACD0))(0x111);
            ((void (*)(DWORD, BYTE *, DWORD))GAME(0x6FC30))(0, PTRAT(PTRAT(piece, 0xD0), 400), 1);
            gl(Disable, 0x498760)(GL_CULL_FACE);
            gl(UniformMatrix4fv, 0x498FB0)((GLint)U32AT(GAME(HOLES), 4), 1, 0, all);
        }
        ((void (*)(BYTE *, DWORD))GAME(0x6A990))(piece + 8, *(WORD *)GAME(ARRAYS_ON));
        ((void (*)(BYTE *))PTRAT(piece, 0x80))(PTRAT(piece, 0x88));
        if (piece[0x10A])
        {
            gl(Enable, 0x498750)(GL_CULL_FACE);
            ((void (*)(DWORD, BYTE *, DWORD))GAME(0x6FC30))(0, NULL, 0);
            ((void (*)(DWORD))GAME(0x6ACD0))(1);
            ((void (*)(DWORD))GAME(0x1F8FC0))(U32AT(GAME(SOLID), 0));
        }
    }
}

static void Prepare(const BYTE *map)
{
    gl(Enable, 0x498750)(GL_POLYGON_OFFSET_FILL);
    gl(PolygonOffset, 0x498930)(F32AT(map, MAP_SHIFT), F32AT(map, MAP_SHIFT + 4));
    ((void (*)(DWORD))GAME(0x73E30))(1);
    gl(CullFace, 0x498700)(GL_BACK);
    *GAME(TURNED) = 0;
    ((void (*)(DWORD))GAME(0x6ACD0))(1);
    ((void (*)(DWORD))GAME(0x1F8FC0))(U32AT(GAME(SOLID), 0));
}

static void Done(void)
{
    gl(CullFace, 0x498700)(GL_BACK);
    gl(Disable, 0x498760)(GL_POLYGON_OFFSET_FILL);
}

/* (FUN_10008eba0) the matrices are there, the game's map is bound and wiped */
static void Cast(BYTE *map)
{
    GLuint theirs = U32AT(PTRAT(map, MAP_FRAME), 8);
    BYTE *light;
    int i, k, dots = (int)U32AT(map, MAP_DOTS);
    while (!g_cast)
        Sleep(0);
    if (g_mode == 1)
    {
        gl(BindFramebuffer, 0x499090)(GL_FRAMEBUFFER, g_lay->frame);
        if (g_whole_at_once || g_making == 0)
            gl(Clear, 0x498630)(GL_DEPTH_BUFFER_BIT);
        g_cast(map);
        if (g_whole_at_once || g_making == PARTS_OF_IT - 1)
        {
            /* (what lies past the edge takes the last dot there is: nothing may stand on it) */
            const int edge[4][4] = {{0, 0, dots, 2}, {0, dots - 2, dots, 2}, {0, 0, 2, dots}, {dots - 2, 0, 2, dots}};
            gl(Enable, 0x498750)(GL_SCISSOR_TEST);
            for (i = 0; i < 4; i++)
            {
                gl(Scissor, 0x498620)(edge[i][0], edge[i][1], edge[i][2], edge[i][3]);
                gl(Clear, 0x498630)(GL_DEPTH_BUFFER_BIT);
            }
            gl(Disable, 0x498760)(GL_SCISSOR_TEST);
        }
        gl(BindFramebuffer, 0x499090)(GL_FRAMEBUFFER, theirs);
        return;
    }
    if (g_mode != 2)
    {
        g_cast(map);
        return;
    }
    pCopyImageSubData(g_lay->picture, GL_TEXTURE_2D, 0, 0, 0, 0, U32AT(PTRAT(map, MAP_PICTURE), 0x58), GL_TEXTURE_2D, 0, 0, 0, 0, dots, dots, 1);
    /* (nothing is let through: it makes the matrix and sets what is to be set. Without its light it does not ask for the grass, which stands in ours) */
    light = PTRAT(map, MAP_LIGHT);
    PTRAT(map, MAP_LIGHT) = NULL;
    g_cast(map);
    PTRAT(map, MAP_LIGHT) = light;
    Prepare(map);
    for (i = k = 0; i < g_mover_count; i++)
    {
        BYTE *thing = g_movers[i].thing;
        /* gone, or in a part that is not shown any more */
        if (g_movers[i].seen != g_picture)
        {
            g_maybe[Hash(thing)] = 0;
            continue;
        }
        if (g_picture - g_movers[i].moved > RESTS)
        {
            /* it stands: into ours, and into the one that is being made */
            gl(BindFramebuffer, 0x499090)(GL_FRAMEBUFFER, g_lay->frame);
            Throw(thing, map);
            gl(BindFramebuffer, 0x499090)(GL_FRAMEBUFFER, theirs);
            Throw(thing, map);
            if (g_making >= 0)
                g_stale = 1;
            g_maybe[Hash(thing)] = 0;
            continue;
        }
        if (((InsideFn)GAME(INSIDE))(PTRAT(map, MAP_SEES), (const float *)(thing + MIDDLE)))
            Throw(thing, map);
        g_movers[k++] = g_movers[i];
    }
    g_mover_count = k;
    /* (two of them may have had one hash) */
    for (i = 0; i < k; i++)
        g_maybe[Hash(g_movers[i].thing)] = 1;
    Done();
}

/* (FUN_10008e2b0) how far the map goes: round the camera ours is laid for */
static char Region(BYTE *map)
{
    float dot;
    int k;
    while (!g_region)
        Sleep(0);
    if (!g_mode)
        return g_region(map);
    ((void (*)(BYTE *, const float *, const BYTE *))GAME(0x188C0))(map + MAP_MIDDLE, g_lay->eye, map + MAP_TURN);
    F32AT(map, MAP_WIDE) = WIDE;
    F32AT(map, MAP_BEFORE) = F32AT(map, MAP_BEHIND) = 8000;
    /* (its middle lies on whole dots: else the edges of the shadows would swim) */
    dot = WIDE * 2 / max(1, (int)U32AT(map, MAP_DOTS));
    for (k = 0; k < 2; k++)
        F32AT(map, MAP_MIDDLE + k * 4) = floorf(F32AT(map, MAP_MIDDLE + k * 4) / dot + 0.5f) * dot;
    return 1;
}

/* which parts of the scene are shown: a word for all of them */
static DWORD Rooms(BYTE *scene)
{
    int n = (int)U32AT(scene, PARTS_LAST), i;
    BYTE *list = PTRAT(scene, PARTS);
    DWORD h = 2166136261u;
    for (i = 0; list && i <= n && i < 4096; i++)
        h = (h ^ (PTRAT(list, i * 8) && U32AT(PTRAT(list, i * 8), PART_SHOWN) ? 1 : 0)) * 16777619u;
    return h;
}

static void Lay_(Lay *l, const float *eye, const float *way, DWORD rooms)
{
    memcpy(l->eye, eye, 12);
    memcpy(l->way, way, 12);
    l->rooms = rooms;
}

static float Apart(const float *a, const float *b) { return sqrtf((a[0] - b[0]) * (a[0] - b[0]) + (a[1] - b[1]) * (a[1] - b[1]) + (a[2] - b[2]) * (a[2] - b[2])); }

/* (FUN_10008e6b0) the map of the sun; way - where its light goes */
static BYTE *g_camera, *g_scene;        /* of the view that is drawn, when it is one of ours */
static void Sun(BYTE *map, const float *way)
{
    float to[3], length;
    const float *eye;
    DWORD rooms;
    ULONGLONG now;
    int other;
    while (!g_sun)
        Sleep(0);
    if (!g_camera || U32AT(g_scene, BY_VIEW) != 1 || !Can(map) || !g_on)
    {
        g_sun(map, way);
        return;
    }
    eye = (const float *)(g_camera + 0x64);
    length = sqrtf(way[0] * way[0] + way[1] * way[1] + way[2] * way[2]);
    if (!(length > 1e-6f))
        return;
    to[0] = way[0] / length, to[1] = way[1] / length, to[2] = way[2] / length;
    rooms = Rooms(g_scene);
    now = GetTickCount64();
    if (g_of != map || now - g_last > 300 || g_new > 300)
    {
        /* another level, a while in the game's own view, a house whose things have come in just now: nothing is known */
        g_use = g_making = -1;
        g_mover_count = 0;
        memset(g_maybe, 0, sizeof g_maybe);
    }
    g_of = map;
    g_last = now;
    g_new = 0;
    other = g_use == 0;
    if (g_use < 0 || Apart(eye, g_lays[g_use].eye) > 2000 || Apart(to, g_lays[g_use].way) > 0.05f)
    {
        /* from the beginning, all at once */
        Lay_(&g_lays[other], eye, to, rooms);
        g_lay = &g_lays[other];
        g_mode = 1;
        g_whole_at_once = 1;
        g_sun(map, g_lay->way);
        g_whole_at_once = 0;
        g_use = other;
        g_making = -1;
        g_stale = 0;
    }
    else if (g_making < 0 && (g_stale || rooms != g_lays[g_use].rooms || Apart(eye, g_lays[g_use].eye) > ASIDE || Apart(to, g_lays[g_use].way) > 0.002f))
    {
        Lay_(&g_lays[other], eye, to, rooms);
        g_making = 0;
        g_stale = 0;
    }
    if (g_making >= 0)
    {
        g_lay = &g_lays[other];
        g_mode = 1;
        g_sun(map, g_lay->way);
        if (++g_making == PARTS_OF_IT)
        {
            g_use = other;
            g_making = -1;
        }
    }
    g_lay = &g_lays[g_use];
    g_mode = 2;
    g_sun(map, g_lay->way);
    g_mode = 0;
}

/* ------------------------------------------------------------------ */

/* (FUN_10004f4a0) the maps of all lights that need it, before a picture */
static void Maps(BYTE *renderer)
{
    static BYTE *held[MOST];
    static DWORD anew[MOST];
    BYTE *view = PTRAT(GAME(VIEW_NOW), 0), *scene = PTRAT(renderer, 0x10);
    int count = 0, i;
    while (!g_maps)
        Sleep(0);
    __try
    {
        if (CameraDraws(view) && scene)
        {
            g_picture++;
            g_camera = PTRAT(view, 0x50);
            g_scene = scene;
            Hold(scene, g_camera, held, anew, &count);
        }
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
    }
    g_maps(renderer);
    g_camera = NULL;
    g_mode = 0;
    for (i = 0; i < count; i++)
        U32AT(held[i], ANEW) |= anew[i];
}

static const Site Places[] = {
    {"MapsOfShadows", 0x4F4A0, 24, "55 48 89 E5 48 8D 64 24 B0 48 89 5D D0 48 89 75 D8 48 89 4D F8 8B 0D 65"},
    {"MapOfTheSun", 0x8E6B0, 24, "53 57 56 41 54 48 8D A4 24 78 FF FF FF 48 89 CB 48 8B 02 48 89 44 24 78"},
    {"RegionOfTheSun", 0x8E2B0, 24, "53 57 56 48 8D 64 24 A0 48 89 CB 40 30 FF 48 8B 43 68 8B 15 60 59 27 00"},
    {"SunShadowPart", 0x8EEE4, 24, "E8 77 AF FE FF 84 C0 0F 84 77 02 00 00 0F 1F 00 48 8B 44 24 60 48 8D 90"},
    {"SunShadow", 0x8EF78, 24, "E8 E3 AE FE FF 84 C0 75 0F 81 A6 E0 00 00 00 FF FF FF 7F E9 CC 01 00 00"},
    {"Inside", INSIDE, 24, "55 48 89 E5 48 8D 64 24 80 48 89 5D A8 48 89 75 B0 48 89 4D F0 48 89 55 F8"},
};

void ShadeStart(BYTE *image)
{
    if (!CameraReady() || !PlacesRight(image, Places, sizeof Places / sizeof Places[0], "shade"))
        return;
    g_region = (RegionFn)Detour(0x8E2B0, 8, (void *)Region);
    g_cast = g_region ? (CastFn)Detour(0x8EBA0, 5, (void *)Cast) : NULL;
    g_sun = g_cast && Lead(0x8EEE4, INSIDE, (void *)PartCasts) && Lead(0x8EF78, INSIDE, (void *)Casts) ? (SunFn)Detour(0x8E6B0, 5, (void *)Sun) : NULL;
    g_maps = g_sun ? (MapsFn)Detour(0x4F4A0, 9, (void *)Maps) : NULL;
    if (!g_maps)
        Log("shade off reason=no-page");
}
