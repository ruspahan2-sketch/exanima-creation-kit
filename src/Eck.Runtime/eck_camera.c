/*
 * The view over the shoulder and the view out of the eyes (0.9.72, the user's point 64): by one key, round and round, back to the game's own.
 *
 * The game has one camera: high over the character, 20 m away, a long lens. Once for every picture it draws (several to a frame: they are laid one over another) it asks that camera's
 * control where it stands by now (FUN_100094720). This lets it answer, and then — in our views — writes another place, other axes, a wider lens and a nearer near plane into the same
 * camera. Everything the game does by its camera goes by ours therefore: what is drawn, the shadows, the pointer's rays, the words over the heads, the ears.
 *
 * What the game takes for granted with a camera up there, and what is done about it:
 *  - it draws only the room he is in and those next to it, the latter through their doors: their own neighbours are drawn too;
 *  - black covers lie over the rooms he does not see into, a roof over him goes away: neither in our views;
 *  - the ground is laid a little over what stands on it, so that the two run into each other, by a number that goes with the distance to him: near by it would cover everything;
 *  - there is nothing over the walls and beyond the ground: a level with a sky gets one there (eck_camera_sky.c), the others stay dark;
 *  - the pointer always looks down at some floor: a level or a rising look ends at so many centimetres before him;
 *  - the pointer is free, the mouse turns the view only while V or the middle button is held: in our views the mouse turns it always, the pointer stays in the middle of the screen and is not
 *    drawn, only a small faint dot while something one can use lies there (0.9.76). A click of the middle button lets it loose, the next one catches it again: the view stands still meanwhile and
 *    he walks on by the keys. It is free, too, as long as one of the game's windows is open, a thing is held with it or V is.
 *
 * He walks by the view (W, A, S, D — the game takes them for a stick of a gamepad: one goes where it points), faces where the view looks in a fight, and strikes at what is in the middle.
 *
 * Out of the eyes (0.9.76) the view belongs to his head. Its place is a point before the face, fast to the bone of the head: it goes with it in his steps, his blows and his falls, only the
 * quickest of its trembling is left out. The mouse says where he wants to look; he looks there as far as a neck lets him, his head turns with the view (the game's own way of posing a head,
 * FUN_100175bf0, takes it from here), and his body comes after it: standing he turns on the spot as soon as it is more than some 40 degrees, on his way he goes where he looks. When something else
 * has him — he is thrown down, lies, gets up, a movement of his own leads him — the view lies in his head and goes and leans with it, the mouse only moves it a little; on his feet again it is
 * level again.
 *
 * Nothing here happens without the key in eck_play.txt, and nothing on another build: every function of the game this calls or leads away is compared with the bytes of V 0.9.5.2g first
 * (Places). With the game's own view each of them does what it always did.
 *
 * The recipe — which of the game's functions these are, how its angles go, how a camera on a boom should behave — comes from ExCamera by NecrosisDev (MIT licence, 2026), a mod made for
 * this very build:
 *
 *   Copyright (c) 2026 NecrosisDev
 *
 *   Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation files (the "Software"), to deal in the Software without
 *   restriction, including without limitation the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit persons to whom the
 *   Software is furnished to do so, subject to the following conditions: The above copyright notice and this permission notice shall be included in all copies or substantial portions of the
 *   Software. THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR
 *   PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR
 *   OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
 *
 * The research: research/evidence/camera_report.md.
 */
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <intrin.h>
#include <math.h>
#include <string.h>
#include "eck_camera.h"
#include "eck_fast.h"
#include "eck_hide.h"
#include "eck_ceiling.h"
#include "eck_open.h"
#include "eck_ground.h"
#include "eck_air.h"
#include "eck_far.h"

static const Site Places[] = {
    {"CameraNow", 0x94720, 24, "53 48 8D 64 24 A0 66 0F 7F 74 24 40 66 44 0F 7F 44 24 50 48 89 CB 0F 28"},
    {"Lens", 0x9F2E0, 24, "53 56 48 8D 64 24 98 66 0F 7F 74 24 40 66 44 0F 7F 44 24 50 48 89 CB 48"},
    {"Axes", 0x1CEB0, 24, "48 89 C8 4C 8B 02 4C 89 01 44 8B 42 08 44 89 41 08 8B 0D E1 98 2D 00 89"},
    {"Looks", 0x11EF40, 24, "53 57 56 48 8D 64 24 A0 30 DB 48 8B 05 2F BA 37 00 48 3B 05 38 0D 3D 00"},
    {"Snapshots", 0x11EB50, 24, "57 56 48 8B 05 37 11 3D 00 48 8B 80 C0 01 00 00 48 8D 3D 79 13 3D 00 48"},
    {"PointerDrawn", 0x13E9C0, 24, "53 57 56 41 54 48 8D A4 24 08 FF FF FF 66 0F 7F B4 24 C0 00 00 00 66 44"},
    {"ButtonTold", 0x22E6B, 24, "48 83 3D 5D 67 47 00 00 74 13 0F B7 D3 48 8B 0D 59 67 47 00 FF 15 4B 67"},
    {"ThingRay", 0x8FB30, 24, "55 48 89 E5 48 8D A4 24 90 FE FF FF 48 89 9D B8 FE FF FF 48 89 BD C0 FE"},
    {"Whole", 0x4FCB0, 24, "48 89 C8 EB 0A 0F 1F 00 48 8B 80 28 01 00 00 48 8B 90 28 01 00 00 8B 52"},
    {"GoodFor", 0x118F80, 24, "53 57 56 48 8D 64 24 C0 48 89 CB 31 F6 83 BB 80 01 00 00 00 0F 86 BA 00"},
    {"Mode", 0x2143B0, 24, "48 8D 64 24 D8 89 C8 3B 05 F3 DD 39 00 0F 84 09 01 00 00 90 89 05 E6 DD"},
    {"Begins", 0x1F9840, 24, "C7 05 66 54 39 00 00 00 00 00 48 8B 05 FF 54 3B 00 48 89 05 08 55 3B 00"},
    {"PointAt", 0x1F98E0, 24, "F3 0F 58 05 78 54 3B 00 F3 0F 59 05 80 54 3B 00 8B 05 BA 53 39 00 48 6B"},
    {"Done", 0x1F9B50, 24, "53 48 8D 64 24 E0 8B 1D 54 51 39 00 C1 EB 02 83 FB 01 0F 8C 1C 01 00 00"},
    {"Colour", 0x1F9AD0, 24, "88 0D BA 52 3B 00 88 15 B5 52 3B 00 44 88 05 AF 52 3B 00 44 88 0D A9 52"},
    {"Pointer", 0x22710, 24, "53 56 48 8D 64 24 D8 48 89 CB 48 89 D6 83 3D 8C 6F 47 00 00 7E 12 8B 05"},
    {"PointerTo", 0x22780, 24, "48 8D 64 24 D8 89 4C 24 20 89 54 24 24 48 8D 54 24 20 48 8B 0D D7 6D 47"},
    {"Wheel", 0x92790, 24, "53 56 48 8D 64 24 B8 66 0F 7F 74 24 20 66 44 0F 7F 44 24 30 48 89 CB 89"},
    {"PlaneHit", 0x8F530, 24, "55 48 89 E5 48 8D 64 24 90 48 89 5D B0 48 89 7D B8 48 89 75 C0 66 0F 7F"},
    {"PointerRay", 0x8F460, 24, "53 56 48 8D 64 24 A8 66 0F 7F 74 24 30 66 44 0F 7F 44 24 40 48 89 C8 0F"},
    {"AimPlane", 0xBFA66, 16, "E8 C5 FA FC FF 48 8B 44 24 50 48 89 44 24 38 8B"},
    {"BlowPlane", 0xAE739, 16, "E8 F2 0D FE FF 48 8B 85 34 FF FF FF 48 89 85 74"},
    {"Intent", 0x11F610, 24, "53 57 56 41 54 41 55 41 56 48 8D 64 24 A8 49 89 CC 48 8B 05 08 12 3D 00"},
    {"Neck", 0x175BF0, 24, "53 56 48 8D A4 24 78 FF FF FF 66 0F 7F 74 24 40 66 44 0F 7F 44 24 50 66"},
    {"NeckAngles", 0x1DC20, 24, "53 56 48 8D 64 24 A8 66 0F 7F 74 24 20 66 44 0F 7F 44 24 30 66 44 0F 7F"},
    {"NeckAxes", 0x1DAB0, 24, "53 48 8D 64 24 A0 66 0F 7F 74 24 40 66 44 0F 7F 44 24 50 48 89 CB 0F 28"},
    {"Explore", 0xBFEA0, 24, "53 57 56 41 54 48 8D A4 24 28 FF FF FF 66 0F 7F B4 24 B0 00 00 00 66 44"},
    {"Sector", 0x58CD0, 24, "53 57 56 41 54 41 55 41 56 41 57 48 8D 64 24 C0 48 89 4C 24 30 31 C0 48"},
    {"Rooms", 0x143C20, 24, "53 57 56 41 54 41 55 41 56 41 57 48 8D 64 24 90 48 89 4C 24 20 49 89 D7"},
    {"Covers", 0x144610, 24, "53 57 56 41 54 41 55 48 8D 64 24 A0 66 0F 7F 74 24 50 48 89 CB 40 B6 01"},
    {"CoversDeep", 0x1444A0, 24, "53 57 56 48 8D 64 24 A0 48 89 4C 24 20 48 8D 0D CC 63 17 00 E8 67 FA F2"},
    {"Roofs", 0x90C00, 24, "53 48 8D 64 24 A0 48 89 CB 48 8D 93 F8 00 00 00 48 8D 4C 24 40 E8 46 8B"},
    {"Between", 0x90710, 24, "55 48 89 E5 48 8D A4 24 70 FE FF FF 48 89 9D 90 FE FF FF 48 89 BD 98 FE"},
    {"Ground", 0x1B8760, 24, "53 57 56 41 54 41 55 41 56 41 57 48 8D A4 24 90 FE FF FF 66 0F 7F B4 24"},
    {"Background", 0x7CB90, 16, "C3 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00"},
    {"ToScreen", 0x4C5F0, 24, "48 8D 64 24 E8 48 89 C8 49 8B 08 48 89 0C 24 41 8B 48 08 89 4C 24 08 F3"},
};

#define VIEW 0x4EFC90           /* the view of the scene: +0x19C, +0x1A0 its size, +0x1C0 the camera, +0x1F0 the scene */
#define CONTROLLER 0x4EFD70     /* what the player may do: +0x48 the camera's control */
#define FOCUS 0x49A980          /* the window of the game's that hears the keys, … */
#define TASK 0x499780           /* the one all the windows of a game in progress lie in: +0xA8 how many, +0xB0 they */
#define MOUSE 0x49A960          /* +0x18, +0x1C where the pointer is, +0x40 its buttons */
#define WINDOW 0x499570
#define WIDTH 0x2ABE20
#define HEIGHT 0x2ABE30
#define HALTED 0x499860         /* how many things keep the game paused */
#define TALK_OPEN 0x569FE0
#define LOOKS 0x4EFD00          /* 1 — the game turns its camera by the mouse; the next — he turns with it */
#define LOOKS_TURNS 0x4EFD10
#define DRAGS 0x4EFDD0          /* what is dragged with the pointer: +8 how */
#define KEYS 0x49CDC0           /* the keys held, as the thread of the steps reads them: 1 W, 2 A, 4 S, 8 D, 0x20 Shift, 0x80 Alt, 0x100 the middle button, 0x200 V */
#define KEY_DOWN 0x4993A0       /* a byte for every key, as the messages told */
#define KEY_W 0x2B72E0          /* which keys the player has chosen: sixteen bytes to each */
#define KEY_A 0x2B72F0
#define KEY_S 0x2B7300
#define KEY_D 0x2B7310
#define KEY_LOOK 0x2B7350       /* the middle button; it is no key: KEY_DOWN never knows it */
#define KEY_TURN 0x2B7360       /* V */
#define BUTTON_TOLD 0x4995D0    /* a way of the game's that is told of every button of the mouse as it goes down (while the player chooses his keys); else 0. +8 — what it is given */
#define MIDDLE 4
#define UNIT 0x2AD3F0           /* the unit of the game's windows, pixels: 4, more when they are made larger */
#define STICK 0x5B29F0          /* where the stick of a gamepad points in the level */
#define STICK_RUNS 0x5B2A10
#define STICK_SPRINTS 0x5B2A20

typedef unsigned __int64 (*SampleFn)(BYTE *control, float offset);
typedef void (*PartFn)(BYTE *part, float offset);
typedef void (*AxesFn)(BYTE *to, const BYTE *from);
typedef void (*PlainFn)(BYTE *of);
typedef BYTE (*LooksFn)(void);
typedef void (*PointerFn)(int *x, int *y);
typedef void (*PointerToFn)(int x, int y);
typedef __int64 (*WheelFn)(BYTE *control, int by);
typedef void (*PlaneFn)(float out[3], BYTE *view, int x, int y, const float plane[4]);
typedef void (*RayFn)(BYTE *view, float x, float y, float out[6]);
typedef unsigned __int64 (*SectorFn)(BYTE *sector);
typedef char (*RoomsFn)(BYTE *level, BYTE *settled);
typedef unsigned __int64 (*CoversFn)(BYTE *level);
typedef __int64 (*BetweenFn)(const float *from, const float *way, const float *to, float length, BYTE *scene);
typedef void (*ToScreenFn)(BYTE *view, float out[3], const float in[3]);
typedef unsigned __int64 (*GroundFn)(BYTE *ground, BYTE *pass);
typedef void (*DrawnFn)(void);
typedef void (*NeckFn)(BYTE *who, float *pose, const float *way, float how);
typedef char (*ThingRayFn)(BYTE *view, float x, float y, BYTE **hit, void *filter);

static SampleFn g_sample;
static LooksFn g_looks;
static PointerFn g_pointer;
static PointerToFn g_pointer_to;
static WheelFn g_wheel;
static PlaneFn g_plane;
static PlainFn g_intent, g_explore, g_covers_deep, g_roofs;
static SectorFn g_sector;
static RoomsFn g_rooms;
static CoversFn g_covers;
static ToScreenFn g_to_screen;
static GroundFn g_ground;
static DrawnFn g_drawn;
static ThingRayFn g_thing_ray;
static NeckFn g_neck_own;

static volatile LONG g_view, g_led;     /* which view is wanted; 1 — the functions are led away */
static int g_ready, g_tell;
static volatile float g_yaw, g_pitch;   /* where the view looks: a heading as the game counts one, atan2(x, z); up is more */
static volatile float g_want;           /* which way the mouse wants it: out of the eyes the neck may not let it there yet, his body turns after it */
static volatile float g_base;           /* which way his body stands, without the jerks of the steps it turns by */
static volatile float g_turns, g_hurry; /* how fast the view turns, radians a second; how fast the mouse wants it to */
static volatile LONG g_neck;            /* 1 — out of the eyes, and he is his own master: his head goes by the view */
static volatile LONG g_carried;         /* 1 — out of the eyes, something has him: the view goes with his head */
static volatile float g_aside, g_lift;  /* how far the mouse has moved it from where the head looks then */
static volatile LONG g_held;            /* the pointer is kept in the middle, the mouse turns the view */
static volatile LONG g_middle;          /* the middle button has gone down so many times since it was asked */
static int g_loose;                     /* the pointer has been let loose with it, till the next time */
static BYTE *volatile g_under;          /* what the game has found under the pointer, asking whether that is within reach */
static volatile int g_good;             /* it is within reach, and of use (Good) */
static volatile DWORD g_looked;         /* when it was asked last */
static float g_far = 350;               /* how far behind him, cm: the wheel */
static LONG g_frame, g_faults;

#define EYES_LENS 54.6f                 /* degrees from top to bottom: 85 from side to side at 16:9 */
#define BEHIND_LENS 47.0f               /* 75 */
#define EYES_NEAR 4.0f
/* Where his eyes are, by the box round the head (+0x10 its middle in the axes of the bone, +0x30 half its size): so much of the half over the middle, so many centimetres before the front of it — before the
   face, for the skin of the whole body is one mesh and the forehead cannot be left out of it. A human: 9.6 cm up, 16.5 ahead */
#define EYES_UP 0.245f
#define EYES_AHEAD 1.1f
#define HUMAN_HEAD 14.7f
#define NECK_ASIDE 1.75f                /* how far from his body's heading he can look, radians: to the sides — 100 degrees, 57 of them the neck's, the others the chest's (CHEST_ASIDE) —, down, up … */
#define NECK_DOWN 1.35f
#define NECK_UP 1.15f
#define CHEST_ASIDE 0.43f
#define HEAD_DOWN 0.70f                 /* … and how far his head bends of it: at 40 degrees his chin is on his chest, the rest his eyes do */
#define HEAD_UP 0.65f
#define NECK_AFTER 0.02f                /* seconds the head is behind its pose */
#define EYES_AFTER 0.04f                /* seconds the view's place is behind that of the head */
#define BEHIND_NEAR 8.0f
#define SHOULDER 35.0f
#define TURN_PER_POINT 0.0025f          /* the game's own, by its setting (+0x180 of the camera's control) */

static float Bound(float v, float lo, float hi) { return v < lo ? lo : v > hi ? hi : v; }
static float Dot(const float *a, const float *b) { return a[0] * b[0] + a[1] * b[1] + a[2] * b[2]; }
static float Ease(float seconds, float over) { return seconds > 0.5f || !(seconds >= 0) ? 1 : 1 - expf(-seconds / over); }

static float Turned(float a)
{
    a = fmodf(a, 6.2831853f);
    return a > 3.1415927f ? a - 6.2831853f : a < -3.1415927f ? a + 6.2831853f : a;
}

/* something went wrong with what the game keeps: its own view then, the rest of the evening if it goes on */
static void Fault(const char *where)
{
    Log("camera fault %s", where);
    if (++g_faults >= 5)
        InterlockedExchange(&g_view, VIEW_GAME);
}

/* ------------------------------------------------------------------ whose view it is */

/* the character the view belongs to; NULL — the game's own is on: nobody there, no level, or the player has not asked for ours */
static BYTE *Whose(void)
{
    BYTE *who = PTRAT(GAME(PLAYER), 0);
    return g_led && g_view != VIEW_GAME && who && *(volatile DWORD *)GAME(IN_LEVEL) && PTRAT(who, 0x18) && PTRAT(PTRAT(who, 0x18), 0x130) ? who : NULL;
}

/* of his state: he lies, rises, is thrown or held (the game's own word for when his head goes where the rest of him does) */
#define NOT_HIS_OWN 0xAC0

static int Dead(BYTE *who) { return (U32AT(who, 0xDF4) & 0x800) || U32AT(who, 0xDF4) == 0xA00; }

/* the dead are looked at from without */
static int ViewOf(BYTE *who) { return Dead(who) ? VIEW_BEHIND : g_view; }

/* where a thing of the scene's lies in the level: the places in the game's records are counted from their sector */
static const float *OriginOf(BYTE *node)
{
    static const float none[3] = {0};
    BYTE *sector = node ? PTRAT(node, 0x130) : NULL;
    return sector ? (const float *)(sector + 0x64) : none;
}

static void PlaceOf(BYTE *who, float out[3])
{
    const float *from = OriginOf(PTRAT(who, 0x18));
    int i;
    for (i = 0; i < 3; i++)
        out[i] = F32AT(who, 0xAB4 + i * 4) + from[i];
}

int CameraView(void) { return g_view; }

/* ------------------------------------------------------------------ the level round the camera */

#pragma pack(push, 4)
/* what a mesh is asked with by a ray (as FUN_10008f720 does it): in the mesh's own axes; the length becomes that of the hit */
typedef struct { unsigned __int64 node; float from, length, at[3], a, way[3], b, inverse[3]; unsigned __int64 stack; DWORD bank; } Ray;
#pragma pack(pop)
typedef char RayIsRight[sizeof(Ray) == 0x48 ? 1 : -1];
typedef int (*MeshRayFn)(BYTE *tree, Ray *ray);

/* thin - a roof: from below there is nothing of its eaves, a ray comes out through its top */
typedef struct { BYTE *mesh; float at[3], round; int thin; } Solid;
static Solid g_solids[256];
static int g_solid_count;

/* one of the people's, or something he wears or holds */
static int OfSomebody(BYTE *mesh)
{
    int i;
    for (i = 0; mesh && i < 16; i++, mesh = PTRAT(mesh, 0x128))
    {
        BYTE *part = PTRAT(mesh, 0x160);
        if (part && ((U32AT(part, 0x0C) & 0x12000000) == 0x12000000 || (U32AT(part, 0x0C) & 0xFF000000) == 0x1A000000))
            return 1;
    }
    return 0;
}

/* whether it stands in the camera's way within `reach` of a place: walls, floors, the ground, doors, whatever is as big as they, the roofs of the kit's houses (they have a ceiling of boards from below: till
   0.9.77 the camera went through it, the user's point 86); no people, no small things. `from` — where its part of the scene is counted from */
static int Stands(BYTE *mesh, const float *from, const float at[3], float reach)
{
    float far_ = 0, round, d;
    BYTE *part;
    int k;
    if (!mesh || (U32AT(mesh, 0x08) & 0x89) != 0x89 || (U32AT(mesh, 0x08) & 0x4000000) || !PTRAT(mesh, 0x3B0) || CeilingOuter(mesh))
        return 0;
    round = F32AT(mesh, 0x2C);
    for (k = 0; k < 3; k++)
    {
        d = F32AT(mesh, 0x20 + k * 4) + from[k] - at[k];
        far_ += d * d;
    }
    if (!(far_ < (round + reach) * (round + reach)))
        return 0;
    part = PTRAT(mesh, 0x160);
    return (part ? round >= 45 && !(U32AT(part, 0x08) & 0x800) : (U32AT(mesh, 0x0C) & 0x200000) != 0 || OpenRoof(mesh)) && !OfSomebody(mesh);
}

/* What stands round him, somewhat farther than it is asked for: by its number in the parts of the scene, so that nothing is touched that is not there any more. In every frame a part of the level's
   things is looked through for more of it: there are 14 000 of them on an island with a town, all of them took half a millisecond */
#define LOOKED_THROUGH 2500
#define SOMEWHAT 250.0f
static struct { int sector, number; BYTE *mesh; } g_near[512];
static int g_near_count, g_scan_sector, g_scan_number;

static BYTE *NumberOf(BYTE *scene, int i, int j, const float **from)
{
    BYTE *sectors = PTRAT(scene, 0x3C8), *sector = sectors && i <= (int)U32AT(scene, 0x3C4) ? PTRAT(sectors, i * 8) : NULL, *meshes = sector ? PTRAT(sector, 0x1D0) : NULL;
    if (!meshes || j > (int)U32AT(sector, 0x1C8))
        return NULL;
    *from = (const float *)(sector + 0x64);
    return PTRAT(meshes, j * 8);
}

/* what stands in the camera's way within `reach` of a place */
static void Solids(BYTE *scene, const float at[3], float reach)
{
    static BYTE *of;
    static float was[3], reached;
    int last = (int)U32AT(scene, 0x3C4), many = LOOKED_THROUGH, i, j, k, gone = 0;
    const float *from = NULL;
    BYTE *sectors = PTRAT(scene, 0x3C8), *mesh;
    g_solid_count = 0;
    if (of != scene || reach > reached + SOMEWHAT / 2 || fabsf(at[0] - was[0]) + fabsf(at[1] - was[1]) + fabsf(at[2] - was[2]) > SOMEWHAT / 2)
    {
        /* another level, another view, or he is somewhere else at once: all of it now */
        g_near_count = g_scan_sector = g_scan_number = 0;
        many = 1 << 30;
    }
    of = scene;
    reached = reach;
    memcpy(was, at, 12);
    for (i = 0; sectors && many > 0 && i <= last + 1 && i < 4096; i++)
    {
        BYTE *sector = g_scan_sector <= last ? PTRAT(sectors, g_scan_sector * 8) : NULL, *meshes = sector ? PTRAT(sector, 0x1D0) : NULL;
        int most = meshes ? min((int)U32AT(sector, 0x1C8), 65535) : -1;
        for (j = g_scan_number; j <= most && many > 0; j++, many--)
        {
            mesh = PTRAT(meshes, j * 8);
            if (g_near_count >= (int)(sizeof g_near / sizeof g_near[0]) || !Stands(mesh, (const float *)(sector + 0x64), at, reach + SOMEWHAT))
                continue;
            for (k = 0; k < g_near_count && g_near[k].mesh != mesh; k++)
                ;
            if (k < g_near_count)
                continue;
            g_near[g_near_count].sector = g_scan_sector;
            g_near[g_near_count].number = j;
            g_near[g_near_count++].mesh = mesh;
        }
        g_scan_number = j;
        if (j > most)
            g_scan_number = 0, g_scan_sector = g_scan_sector < last ? g_scan_sector + 1 : 0;
    }
    for (i = 0; i < g_near_count; i++)
    {
        mesh = NumberOf(scene, g_near[i].sector, g_near[i].number, &from);
        if (mesh != g_near[i].mesh || !Stands(mesh, from, at, reach + SOMEWHAT))
        {
            /* (it is gone, has another number now or lies behind: it is found again if it is there) */
            gone++;
            g_near[i--] = g_near[--g_near_count];
            continue;
        }
        if (g_solid_count < (int)(sizeof g_solids / sizeof g_solids[0]) && Stands(mesh, from, at, reach))
        {
            Solid *s = &g_solids[g_solid_count++];
            s->mesh = mesh;
            s->round = F32AT(mesh, 0x2C);
            s->thin = OpenRoof(mesh);
            for (k = 0; k < 3; k++)
                s->at[k] = F32AT(mesh, 0x20 + k * 4) + from[k];
        }
    }
    /* (something has been taken out of a part: the others in it have new numbers) */
    if (gone > 8)
        of = NULL;
}

/* how far one gets from a place in a direction, of so many centimetres, before something stands there */
static float Free(const float at[3], const float way[3], float length)
{
    int i, k;
    for (i = 0; i < g_solid_count; i++)
    {
        Solid *s = &g_solids[i];
        BYTE *mesh = s->mesh;
        const float *axes = (const float *)(mesh + 0x40), *from = OriginOf(mesh);
        float to[3], along, off = 0;
        Ray ray;
        for (k = 0; k < 3; k++)
            to[k] = s->at[k] - at[k];
        along = Bound(Dot(to, way), 0, length);
        for (k = 0; k < 3; k++)
            off += (to[k] - way[k] * along) * (to[k] - way[k] * along);
        if (off > s->round * s->round)
            continue;
        memset(&ray, 0, sizeof ray);
        for (k = 0; k < 3; k++)
            to[k] = at[k] - from[k] - axes[9 + k];
        for (k = 0; k < 3; k++)
        {
            ray.at[k] = Dot(to, axes + 3 * k);
            ray.way[k] = Dot(way, axes + 3 * k);
        }
        ray.length = length;
        ray.bank = 1;       /* the scratch place of whoever looks, not of the steps of the world: another thread is at that */
        if ((*(MeshRayFn *)(mesh + 0x3B0))(PTRAT(mesh, 0x3B8), &ray) >= 0 && ray.length < length)
            length = max(0, ray.length);
        else if (s->thin)
        {
            /* back from the far end: what is met there is the last there was on the way */
            for (k = 0; k < 3; k++)
            {
                ray.at[k] = Dot(to, axes + 3 * k) + ray.way[k] * length;
                ray.way[k] = -ray.way[k];
            }
            ray.length = length;
            if ((*(MeshRayFn *)(mesh + 0x3B0))(PTRAT(mesh, 0x3B8), &ray) >= 0 && ray.length < length)
                length = max(0, length - ray.length);
        }
    }
    return length;
}

/* the same for a camera, that has a size: the middle and four rays round it */
static float FreeWide(const float at[3], const float way[3], float length, const float axes[9], float wide)
{
    float free_ = Free(at, way, length);
    int i, k;
    for (i = 0; i < 4; i++)
    {
        float side[3], from[3], n = 0, room;
        for (k = 0; k < 3; k++)
        {
            side[k] = axes[k] * (i & 1 ? wide : -wide) + axes[3 + k] * (i & 2 ? wide : -wide);
            n += side[k] * side[k];
        }
        n = sqrtf(n);
        for (k = 0; k < 3; k++)
            side[k] /= n;
        room = Free(at, side, n);
        room = room >= n ? n : room * 0.8f;
        for (k = 0; k < 3; k++)
            from[k] = at[k] + side[k] * room;
        free_ = min(free_, Free(from, way, length));
    }
    return free_;
}

/* ------------------------------------------------------------------ where the camera stands */

/* a way of being turned: a quaternion of three axes — to the right, up, back */
typedef struct { float x, y, z, w; } Turn;

static Turn TurnOf(const float a[9])
{
    Turn q;
    float n = a[0] + a[4] + a[8], s;
    if (n > 0)
    {
        s = sqrtf(n + 1) * 2;
        q.w = s / 4, q.x = (a[5] - a[7]) / s, q.y = (a[6] - a[2]) / s, q.z = (a[1] - a[3]) / s;
    }
    else if (a[0] > a[4] && a[0] > a[8])
    {
        s = sqrtf(max(1e-6f, 1 + a[0] - a[4] - a[8])) * 2;
        q.w = (a[5] - a[7]) / s, q.x = s / 4, q.y = (a[3] + a[1]) / s, q.z = (a[6] + a[2]) / s;
    }
    else if (a[4] > a[8])
    {
        s = sqrtf(max(1e-6f, 1 + a[4] - a[0] - a[8])) * 2;
        q.w = (a[6] - a[2]) / s, q.x = (a[3] + a[1]) / s, q.y = s / 4, q.z = (a[7] + a[5]) / s;
    }
    else
    {
        s = sqrtf(max(1e-6f, 1 + a[8] - a[0] - a[4])) * 2;
        q.w = (a[1] - a[3]) / s, q.x = (a[6] + a[2]) / s, q.y = (a[7] + a[5]) / s, q.z = s / 4;
    }
    return q;
}

static void AxesOf(Turn q, float a[9])
{
    a[0] = 1 - 2 * (q.y * q.y + q.z * q.z), a[1] = 2 * (q.x * q.y + q.z * q.w), a[2] = 2 * (q.x * q.z - q.y * q.w);
    a[3] = 2 * (q.x * q.y - q.z * q.w), a[4] = 1 - 2 * (q.x * q.x + q.z * q.z), a[5] = 2 * (q.y * q.z + q.x * q.w);
    a[6] = 2 * (q.x * q.z + q.y * q.w), a[7] = 2 * (q.y * q.z - q.x * q.w), a[8] = 1 - 2 * (q.x * q.x + q.y * q.y);
}

/* from one to the other, so much of the way */
static Turn Between(Turn a, Turn b, float t)
{
    float c = a.x * b.x + a.y * b.y + a.z * b.z + a.w * b.w, ka = 1 - t, kb = t, angle, n;
    Turn q;
    if (c < 0)
        c = -c, b.x = -b.x, b.y = -b.y, b.z = -b.z, b.w = -b.w;
    if (c < 0.9995f)
    {
        angle = acosf(c);
        ka = sinf(ka * angle) / sinf(angle), kb = sinf(kb * angle) / sinf(angle);
    }
    q.x = a.x * ka + b.x * kb, q.y = a.y * ka + b.y * kb, q.z = a.z * ka + b.z * kb, q.w = a.w * ka + b.w * kb;
    n = sqrtf(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w);
    q.x /= n, q.y /= n, q.z /= n, q.w /= n;
    return q;
}

/* what is so for one frame: all the pictures it is made of are taken from here */
static struct
{
    LONG frame;                 /* of which frame it is; 0 — of none */
    BYTE *who;
    int view;
    DWORD state;
    LARGE_INTEGER at;
    float head[3], high;        /* his eyes from the place the game's camera looks at; how high the shoulder view goes: both without their shaking */
    float boom, wait;           /* how far behind it is by now; for how long it does not go back yet */
    float from[3], blend;       /* going from one view to the other: from where, how much of it is left */
    float axes[9], off[3];      /* what it is: the axes, the place from the one the game's camera looks at */
    float lens, near_;
    float eye[3];               /* its place in the level */
    float eyes[3];              /* the point before his face from the place the game's camera looks at, without the quickest of its trembling */
    Turn head_turn, turn, turn_from;    /* how his head is turned, the same way; how the view is; from where it comes, … */
    float turning, over;        /* … how much of that way is left, how many seconds it takes */
    int mode;                   /* what it goes by: the view, and whether his head has it */
    float since;                /* for how long his body has been saying the other thing about whether he is his own master */
    float calm;                 /* for how long the mouse has not been quick */
    float held, wish_pitch;     /* for how long something has had him; how high he looked before that */
    float first_aside, first_lift;      /* how far from the head's own look it was when that began: it goes there by itself */
} g_now;

static BYTE *g_put;             /* the game's camera ours is written into, and what was there */
static float g_put_near, g_put_axes[9];

#define HIDDEN 64
static BYTE *volatile g_hidden[HIDDEN];     /* not drawn: the head he looks out of and what is on it */
static volatile LONG g_hidden_count;

static void Axes(float yaw, float pitch, float a[9])
{
    float sy = sinf(yaw), cy = cosf(yaw), sp = sinf(pitch), cp = cosf(pitch);
    a[0] = -cy, a[1] = 0, a[2] = sy;                    /* to the right */
    a[3] = -sy * sp, a[4] = cp, a[5] = -cy * sp;        /* up */
    a[6] = -sy * cp, a[7] = -sp, a[8] = -cy * cp;       /* back */
}

/* the head and all that hangs on it */
static void HideHead(BYTE *head)
{
    int n = 0, i, k;
    if (head)
        g_hidden[n++] = head;
    for (i = 0; i < n; i++)
    {
        BYTE *list = PTRAT(g_hidden[i], 0x120);
        int last = (int)U32AT(g_hidden[i], 0x118);
        for (k = 0; list && k <= last && k < HIDDEN && n < HIDDEN; k++)
            if (PTRAT(list, k * 8))
                g_hidden[n++] = PTRAT(list, k * 8);
    }
    InterlockedExchange(&g_hidden_count, n);
}

/* his head at the moment of this picture: the middle of its own axes, a little up — his eyes, but within it; and the point before the face the view goes by, with the axes of the bone */
static int Eyes(BYTE *who, float offset, float out[3], float before[3], float axes[9], float *size, BYTE **head)
{
    BYTE *part = PTRAT(who, 0x11E0), *node = part ? PTRAT(part, 0x18) : NULL;
    const float *from = OriginOf(node), *rows = (const float *)(node + 0xA0);
    float n, high, ahead;
    int i;
    *head = node;
    *size = 1;
    if (!node || PTRAT(part, 0x580) != who || !PTRAT(node, 0x130))
        return 0;
    ((PartFn)PTRAT(PTRAT(part, 0), 0x140))(part, offset);
    /* (the axes of somebody half as large again are half as long again) */
    n = sqrtf(Dot(rows + 4, rows + 4));
    if (!(n > 0.2f && n < 6))
        return 0;
    *size = Bound(F32AT(node, 0x34) * n / HUMAN_HEAD, 0.4f, 6);
    high = Bound((F32AT(node, 0x14) + F32AT(node, 0x34) * EYES_UP) * n, 0, 90);
    ahead = Bound((F32AT(node, 0x18) + F32AT(node, 0x38)) * n + EYES_AHEAD, 6, 120);
    for (i = 0; i < 3; i++)
    {
        out[i] = rows[12 + i] + from[i] + rows[4 + i] / n * high;
        before[i] = out[i] + rows[8 + i] / n * ahead;
        axes[i] = -rows[i] / n, axes[3 + i] = rows[4 + i] / n, axes[6 + i] = -rows[8 + i] / n;      /* (as the camera's: to the right, up, back) */
    }
    return out[0] == out[0] && out[1] == out[1] && out[2] == out[2] && axes[8] == axes[8];
}

/* a part of his body by the number of its bone: 8 the chest, 9 the head */
static BYTE *PartNumber(BYTE *who, DWORD number)
{
    BYTE *list = PTRAT(who, 0x918);
    int n = (int)U32AT(who, 0x910), i;
    for (i = 0; list && i < n && i < 128; i++)
        if (PTRAT(list, i * 8) && U32AT(PTRAT(list, i * 8), 0x468) == number)
            return PTRAT(list, i * 8);
    return NULL;
}

/* For the kit's own checks: what every frame was, in a ring a tool reads out of the game (work/trig/hv_try.py, `trace`) */
#define TRACE_ROWS 8192
#define TRACE_WIDE 48
static float *g_trace;
static volatile LONG g_trace_at;
static void Trace(BYTE *who, const float base[3], const BYTE *head, const BYTE *chest)
{
    static LARGE_INTEGER first;
    LARGE_INTEGER now, second;
    float *t;
    int i, k;
    if (!g_trace)
    {
        g_trace = (float *)VirtualAlloc(NULL, TRACE_ROWS * TRACE_WIDE * 4, MEM_RESERVE | MEM_COMMIT, PAGE_READWRITE);
        QueryPerformanceCounter(&first);
        Log("camera trace %p at %p rows %d of %d", (void *)g_trace, (void *)&g_trace_at, TRACE_ROWS, TRACE_WIDE);
        if (!g_trace)
            return;
    }
    QueryPerformanceCounter(&now);
    QueryPerformanceFrequency(&second);
    t = g_trace + (size_t)(g_trace_at % TRACE_ROWS) * TRACE_WIDE;
    memset(t, 0, TRACE_WIDE * 4);
    t[0] = (float)((now.QuadPart - first.QuadPart) * 1000.0 / second.QuadPart);
    t[1] = g_yaw, t[2] = g_pitch;
    for (i = 0; i < 3; i++)
    {
        t[3 + i] = base[i];
        t[6 + i] = g_now.off[i];
        t[9 + i] = -g_now.axes[6 + i];                          /* where the view looks, and what is up in it */
        t[12 + i] = g_now.axes[3 + i];
        for (k = 0; head && k < 4; k++)
            t[15 + k * 3 + i] = F32AT(head, 0xA0 + k * 16 + i * 4);     /* the axes of the head, its place */
        for (k = 0; chest && k < 3; k++)
            t[27 + k * 3 + i] = F32AT(chest, 0xA0 + k * 16 + i * 4);
    }
    for (i = 0; head && i < 3; i++)
        t[24 + i] += OriginOf((BYTE *)head)[i] - base[i];
    t[36] = F32AT(who, 0xAD4);
    t[37] = atan2f(F32AT(who, 0xA48), F32AT(who, 0xA50));
    t[38] = (float)(U32AT(who, 0xDF4) & 0xFFFFF);
    t[39] = F32AT(who, 0xD08);
    t[40] = F32AT(who, 0xD0C);
    t[41] = F32AT(who, 0xD10);
    t[42] = (float)who[0x12FE];
    t[43] = (float)U32AT(who, 0x9B8);
    t[44] = (float)((now.QuadPart - g_now.at.QuadPart) * 1e6 / second.QuadPart);        /* what it has taken so far, millionths of a second */
    t[45] = (float)g_carried;
    t[46] = g_want;
    t[47] = g_base;
    InterlockedIncrement(&g_trace_at);
}

/* 1 — he is his own master: nothing has thrown him, holds him or leads him. The game's word for it (NOT_HIS_OWN) comes late or not at all — a push lays him down and he gets up, and it stays 0 —, his body
   shows it: the chest leans by more than 45 degrees, the head by 65, or a blow has turned it aside. `was` — whether he has been until now: he is again when he stands upright */
static int HisOwn(BYTE *who, const float head[9], const float *chest, int was)
{
    float aside;
    if ((U32AT(who, 0xDF4) & NOT_HIS_OWN) || (int)U32AT(who, 0x9B8) >= 0x2C || MotionLed(who))
        return 0;
    if ((chest && chest[1] < sqrtf(Dot(chest, chest)) * (was ? 0.70f : 0.88f)) || head[4] < (was ? 0.42f : 0.60f))
        return 0;
    /* (when the mouse is quick his head is behind it by itself; and it comes to itself slowly when he has got up: +0xD10) */
    aside = fabsf(Turned(atan2f(-head[6], -head[8]) - F32AT(who, 0xAD4) - F32AT(who, 0xD0C)));
    return aside < (was ? 0.8f : 0.35f) || g_now.calm < 0.35f || F32AT(who, 0xD10) < 0.9f;
}

/* How the view is turned in this frame. `real` — the axes of the bone of his head, `chest` — what is up for his chest */
static void Look(BYTE *who, int seen, const float real[9], const float *chest, int anew, float seconds)
{
    static float wanted;
    float base = F32AT(who, 0xAD4), local[9], way[9], all[9], x, y, z, n;
    int was = anew || !(g_now.mode & 1), own, mode, i, k;
    Turn goal;
    g_now.calm = anew || fabsf(g_turns) > 1 || fabsf(g_hurry) > 1 ? 0 : g_now.calm + seconds;
    own = seen != VIEW_EYES || HisOwn(who, real, chest, was);
    /* what shakes him for a moment does not come and go with every frame */
    g_now.since = own == was || anew || seen != VIEW_EYES ? 0 : g_now.since + seconds;
    if (own != was && seen == VIEW_EYES && !anew && g_now.since < (was ? 0.03f : 0.15f))
        own = was;
    mode = seen * 2 + !own;
    g_base = anew ? base : Turned(g_base + Turned(base - g_base) * Ease(seconds, 0.05f));
    g_now.head_turn = anew ? TurnOf(real) : Between(g_now.head_turn, TurnOf(real), Ease(seconds, 0.05f));
    g_hurry = anew || seconds < 0.0005f ? 0 : g_hurry + (Bound(Turned(g_want - wanted) / seconds, -12, 12) - g_hurry) * Ease(seconds, 0.03f);
    wanted = g_want;
    if (seen == VIEW_EYES && g_now.mode / 2 != VIEW_EYES)
    {
        /* from without one may have looked at him from before: his own look is ahead */
        if (fabsf(Turned(g_want - g_base)) > NECK_ASIDE)
            g_want = g_base;
        g_pitch = Bound(g_pitch, -0.6f, 0.4f);
    }
    if (seen != VIEW_EYES && g_now.mode / 2 == VIEW_EYES)
        g_want = g_yaw;     /* (what his neck had not let him see yet he does not want any more) */
    if (anew || mode != g_now.mode)
    {
        /* it goes from where it is to where it shall be */
        g_now.turning = anew ? 0.0f : 1.0f;
        g_now.turn_from = g_now.turn;
        g_now.over = g_now.mode / 2 != seen ? 0.25f : own ? 0.6f : 0.15f;
        if (!own)
        {
            /* where the view looks by now in the axes of his head: from there it goes to where the head looks */
            if (anew)
                g_now.turn = g_now.head_turn;
            AxesOf(g_now.turn, way);
            AxesOf(g_now.head_turn, local);
            x = Dot(way + 6, local), y = -Dot(way + 6, local + 3), z = Dot(way + 6, local + 6);
            g_now.first_aside = atan2f(x, z);
            g_now.first_lift = asinf(Bound(y, -1, 1));
            g_aside = g_lift = 0;
            g_now.held = 0;
            g_now.wish_pitch = g_pitch;
        }
        else if (g_now.mode == seen * 2 + 1)
        {
            /* a blow that has only shaken him: he looks where he looked; after a fall — the way he looks by now, but level */
            if (g_now.held > 0.7f)
                g_want = g_yaw;
            g_pitch = g_now.wish_pitch;
        }
        g_now.mode = mode;
    }
    InterlockedExchange(&g_carried, seen == VIEW_EYES && !own);
    InterlockedExchange(&g_neck, seen == VIEW_EYES && !(U32AT(who, 0xDF4) & NOT_HIS_OWN));
    if (own)
    {
        x = g_yaw;
        g_yaw = seen == VIEW_EYES ? Turned(g_base + Bound(Turned(g_want - g_base), -NECK_ASIDE, NECK_ASIDE)) : g_want;
        g_turns = anew || seconds < 0.0005f ? 0 : g_turns + (Bound(Turned(g_yaw - x) / seconds, -12, 12) - g_turns) * Ease(seconds, 0.03f);
        Axes(g_yaw, g_pitch, way);
        goal = TurnOf(way);
    }
    else
    {
        n = 1 - Ease(seconds, 0.35f);
        g_now.held += seconds;
        g_now.first_aside *= n;
        g_now.first_lift *= n;
        /* (the same axes in the space of the head: its own are to the right, up and back) */
        Axes(g_now.first_aside + g_aside, Bound(g_now.first_lift + g_lift, -1.3f, 1.3f), local);
        AxesOf(g_now.head_turn, way);
        for (i = 0; i < 3; i++)
            for (k = 0; k < 3; k++)
                all[i * 3 + k] = -local[i * 3] * way[k] + local[i * 3 + 1] * way[3 + k] - local[i * 3 + 2] * way[6 + k];
        goal = TurnOf(all);
        g_turns = 0;
    }
    g_now.turning = max(0.0f, g_now.turning - seconds / g_now.over);
    n = g_now.turning * g_now.turning * (3 - 2 * g_now.turning);
    g_now.turn = n > 0 ? Between(goal, g_now.turn_from, n) : goal;
    AxesOf(g_now.turn, g_now.axes);
    if (!own)
    {
        /* what the view would be, were it level: he strikes by it, and it goes on from there when he is up again. One who lies looks along himself: up — to his feet, down — over his head */
        x = -g_now.axes[6], y = -g_now.axes[7], z = -g_now.axes[8];
        g_yaw = atan2f(x - g_now.axes[3] * y, z - g_now.axes[5] * y);
        g_pitch = Bound(asinf(Bound(y, -1, 1)), -0.9f, 0.7f);
    }
}

/* the camera of a frame */
static void Think(BYTE *who, const float base[3], float offset)
{
    BYTE *node, *chest, *view = PTRAT(GAME(VIEW), 0), *scene = view ? PTRAT(view, 0x1F0) : NULL;
    int seen = ViewOf(who), anew, i;
    float eyes[3], before[3], real[9], place[3], up[3] = {0, 1, 0}, seconds, a, way[3], n, free_, want, to[3], size;
    LARGE_INTEGER now, second;
    QueryPerformanceCounter(&now);
    QueryPerformanceFrequency(&second);
    seconds = (float)((now.QuadPart - g_now.at.QuadPart) / (double)second.QuadPart);
    g_now.at = now;
    PlaceOf(who, place);
    if (!Eyes(who, offset, eyes, before, real, &size, &node))
    {
        node = NULL;
        memcpy(eyes, place, 12);
        eyes[1] += 60;          /* (+0xAB4 is the middle of him) */
        memcpy(before, eyes, 12);
        Axes(g_yaw, 0, real);
    }
    anew = g_now.who != who || g_now.frame == 0 || g_frame - g_now.frame > 30 || seconds > 0.5f || seconds < 0 ||
           fabsf(eyes[0] - base[0] - g_now.head[0]) + fabsf(eyes[2] - base[2] - g_now.head[2]) > 400;
    if (anew)
    {
        /* (behind him, whichever way he stands) */
        if (g_now.who != who || g_now.frame == 0)
        {
            g_want = g_yaw = atan2f(F32AT(who, 0xA08), F32AT(who, 0xA10));
            g_pitch = seen == VIEW_BEHIND ? -0.2f : 0;
        }
        g_now.view = seen;
        g_now.blend = 0;
        g_now.boom = -1;
        g_now.wait = 0;
    }
    /* the place of the head, not its shaking: every step throws it, a blow more so. (The game's camera looks at a place that goes evenly: all is counted from there) */
    a = anew ? 1 : Ease(seconds, 0.12f);
    for (i = 0; i < 3; i++)
        g_now.head[i] += (eyes[i] - base[i] - g_now.head[i]) * a;
    a = anew ? 1 : Ease(seconds, 0.25f);
    g_now.high += (max(eyes[1], place[1] + 60) - base[1] - g_now.high) * a;
    /* out of his eyes it is there: only what is quicker than some hundredths of a second is left out */
    a = anew ? 1 : Ease(seconds, EYES_AFTER);
    for (i = 0; i < 3; i++)
        g_now.eyes[i] += (before[i] - base[i] - g_now.eyes[i]) * a;

    chest = PartNumber(who, 8);
    if (chest && PTRAT(chest, 0x18))
    {
        ((PartFn)PTRAT(PTRAT(chest, 0), 0x140))(chest, offset);
        chest = PTRAT(chest, 0x18);
    }
    else
        chest = NULL;
    Look(who, seen, real, chest ? (const float *)(chest + 0xB0) : NULL, anew, seconds);
    if (seen != g_now.view)
    {
        /* from where it stands now to where it will */
        memcpy(g_now.from, g_now.off, 12);
        g_now.blend = 1;
        g_now.view = seen;
        if (seen == VIEW_BEHIND)
            g_now.boom = 0;
    }
    if (scene)
        Solids(scene, eyes, seen == VIEW_EYES && g_now.blend <= 0 ? 60 + 60 * size : g_far + 120);
    if (seen == VIEW_EYES)
    {
        /* not into a wall nor the floor: from the neck there */
        float neck[3];
        for (i = 0; i < 3; i++)
        {
            neck[i] = eyes[i] - real[3 + i] * 14 * size;
            to[i] = base[i] + g_now.eyes[i];
            way[i] = to[i] - neck[i];
        }
        n = sqrtf(Dot(way, way));
        for (i = 0; i < 3; i++)
            way[i] /= n;
        free_ = Free(neck, way, n + 9) - 9;
        free_ = Bound(free_, 0, n);
        for (i = 0; i < 3; i++)
            g_now.off[i] = neck[i] + way[i] * free_ - base[i];
        g_now.lens = EYES_LENS;
        g_now.near_ = EYES_NEAR;
    }
    else
    {
        float pivot[3], side = SHOULDER, over = 18;
        want = g_far;
        for (i = 0; i < 3; i++)
            pivot[i] = base[i] + (i == 1 ? g_now.high : g_now.head[i] * 0.6f);
        /* over his head as far as the roof lets it */
        pivot[1] += max(0, Free(pivot, up, over + 14) - 14);
        /* to the shoulder as far as the wall does */
        side = max(0, Free(pivot, g_now.axes, side + 14) - 14);
        for (i = 0; i < 3; i++)
            pivot[i] += g_now.axes[i] * side;
        free_ = FreeWide(pivot, g_now.axes + 6, want + 10, g_now.axes, 12) - 10;
        free_ = max(0, free_);
        /* at once nearer, slowly away again: what goes by between him and the camera does not pump it */
        if (g_now.boom < 0)
            g_now.boom = free_;
        else if (free_ < g_now.boom)
        {
            /* (a wall — at once; the wheel — not so) */
            g_now.boom = free_ < want - 1 ? free_ : g_now.boom + (free_ - g_now.boom) * Ease(seconds, 0.12f);
            g_now.wait = free_ < want - 1 ? 0.25f : 0;
        }
        else if (g_now.wait > 0)
            g_now.wait -= seconds;
        else
            g_now.boom += (free_ - g_now.boom) * Ease(seconds, 0.30f);
        for (i = 0; i < 3; i++)
            g_now.off[i] = pivot[i] + g_now.axes[6 + i] * g_now.boom - base[i];
        g_now.lens = BEHIND_LENS;
        g_now.near_ = BEHIND_NEAR;
    }
    if (g_now.blend > 0)
    {
        float t;
        g_now.blend = max(0, g_now.blend - seconds / 0.25f);
        t = g_now.blend * g_now.blend * (3 - 2 * g_now.blend);
        for (i = 0; i < 3; i++)
            g_now.off[i] += (g_now.from[i] - g_now.off[i]) * t;
        g_now.lens += (seen == VIEW_EYES ? BEHIND_LENS - EYES_LENS : EYES_LENS - BEHIND_LENS) * t;
        g_now.near_ = EYES_NEAR;
    }
    /* so near that it would look into his head */
    for (i = 0, n = 0; i < 3; i++)
        n += (base[i] + g_now.off[i] - eyes[i]) * (base[i] + g_now.off[i] - eyes[i]);
    size = max(1, size) * max(1, size);
    HideHead(n < 45 * 45 * size ? node : NULL);
    if (n < 60 * 60 * size)
        g_now.near_ = EYES_NEAR;
    g_now.who = who;
    g_now.state = U32AT(who, 0xDF4);
    if (g_tell)
    {
        /* for the kit's own checks: once a second, how long a frame takes and where all is */
        static ULONGLONG told;
        static float longest, sum;
        static int frames;
        Trace(who, base, node, chest);
        frames++;
        sum += seconds;
        longest = max(longest, seconds);
        if (GetTickCount64() - told > 1000)
        {
            Log("camera now view=%d frame=%.1f..%.1f ms boom=%.0f of %.0f solids=%d hidden=%ld yaw=%.2f pitch=%.2f high=%.0f head=%.0f %.0f %.0f raw=%.0f %.0f %.0f held=%ld state=%X at=%.0f %.0f %.0f thread=%lu", seen,
                sum / frames * 1000, longest * 1000, g_now.boom, g_far, g_solid_count, g_hidden_count, g_yaw, g_pitch, g_now.high, g_now.head[0], g_now.head[1], g_now.head[2], eyes[0] - base[0], eyes[1] - base[1],
                eyes[2] - base[2], g_held, g_now.state, base[0], base[1], base[2], GetCurrentThreadId());
            told = GetTickCount64();
            longest = sum = 0;
            frames = 0;
        }
    }
}

/* The ground ends 44 m before such a view (eck_ground.c), what stands on it at 125 m: under an open sky a haze hides that end. On — for this frame; off — as the level has it (FUN_10007bbd0) */
/* Nothing past the haze is drawn in our views (the game's far plane is 125 m): the pictures of the water come again after 96 m, and that far they would show those of the shore he stands on */
#define HAZE 9700.0f
static float g_put_far;
static int Hazy(void)
{
    BYTE *who = PTRAT(GAME(PLAYER), 0), *scene = who ? SceneOf(who) : NULL, *env = scene ? PTRAT(scene, 0x1C08) : NULL;
    return env && env[0x329];
}

static void Haze(BYTE *who, int on)
{
    BYTE *scene = SceneOf(who), *env = scene ? PTRAT(scene, 0x1C08) : NULL;
    float far_;
    if (!env || !env[0x329])
        return;
    far_ = F32AT(env, 0x58) * F32AT(env, 0x58) * F32AT(env, 0x318) + 100;
    F32AT(env, 0x38) = on ? min(far_, HAZE) : far_;
}

static void Write(BYTE *camera, BYTE *lens, const float place[3])
{
    memcpy(camera + 0x40, g_now.axes, 36);
    memcpy(camera + 0x64, place, 12);
    memcpy(camera + 0x70, g_now.axes, 36);
    memcpy(camera + 0x94, place, 12);
    F32AT(camera, 0x1C8) = g_now.lens;
    F32AT(camera, 0x1CC) = g_now.near_;
    if (g_put_far > HAZE)
        F32AT(camera, 0x1D0) = Hazy() ? FarEnd() > 0 ? FarEnd() * 1.5f : HAZE : g_put_far;       /* (the copies of what is far lie in the same depth: eck_far.c) */
    U32AT(camera, 0xE4) = 1;
    ((AxesFn)GAME(0x1CEB0))(camera + 0xA0, camera + 0x40);
    ((PlainFn)GAME(0x9F2E0))(lens);
}

/* the game's own again: its control has written the place, the axes and the lens already, the rest is put back */
static void Leave(BYTE *camera, BYTE *lens)
{
    if (g_put != camera)
        return;
    g_put = NULL;
    g_now.frame = 0;
    g_neck = g_carried = 0;
    InterlockedExchange(&g_hidden_count, 0);
    if (PTRAT(GAME(PLAYER), 0))
        Haze(PTRAT(GAME(PLAYER), 0), 0);
    if (F32AT(camera, 0x1CC) == g_now.near_ || F32AT(camera, 0x1CC) == EYES_NEAR || F32AT(camera, 0x1CC) == BEHIND_NEAR)
    {
        F32AT(camera, 0x1CC) = g_put_near;
        if (g_put_far > 0)
            F32AT(camera, 0x1D0) = g_put_far;
        memcpy(camera + 0x70, g_put_axes, 36);
    }
    U32AT(camera, 0xE4) = 1;
    ((AxesFn)GAME(0x1CEB0))(camera + 0xA0, camera + 0x40);
    ((PlainFn)GAME(0x9F2E0))(lens);
}

static unsigned __int64 OnSample(BYTE *self, float offset)
{
    unsigned __int64 answer = g_sample(self, offset);
    __try
    {
        BYTE *who = Whose(), *control = PTRAT(GAME(CONTROLLER), 0), *view = PTRAT(GAME(VIEW), 0), *camera = PTRAT(self, 0x190), *lens = PTRAT(self, 0x130), *target;
        float base[3];
        int i;
        if (!control || PTRAT(control, 0x48) != self || !view || !camera || PTRAT(view, 0x1C0) != camera || !lens || PTRAT(lens, 0x50) != camera)
            __leave;
        if (!who || (target = PTRAT(camera, 0x1D8)) == NULL)
        {
            Leave(camera, lens);
            __leave;
        }
        if (g_put != camera)
        {
            g_put = camera;
            g_put_near = F32AT(camera, 0x1CC);
            g_put_far = F32AT(camera, 0x1D0);
            memcpy(g_put_axes, camera + 0x70, 36);
        }
        /* where the game's camera looks: he, at the moment of this picture */
        memcpy(base, target + 0x64, 12);
        if (g_now.frame != g_frame || g_now.who != who)
        {
            Think(who, base, offset);
            g_now.frame = g_frame;
            for (i = 0; i < 3; i++)
                g_now.eye[i] = base[i] + g_now.off[i];
        }
        for (i = 0; i < 3; i++)
            base[i] += g_now.off[i];
        Write(camera, lens, base);
        Haze(who, 1);
        GroundSeenFar();
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Fault("place");
    }
    return answer;
}

/* ------------------------------------------------------------------ the mouse */

static int Down(DWORD binding) { return GAME(KEY_DOWN)[U32AT(GAME(binding), 0) & 0xFF] != 0; }

/* One of the game's windows is open: the bag, somebody else's, the powers … They lie in one list with the view of the scene itself; what a thing is called and is good for comes up by itself
   under the pointer, that one does not count. When he has come back into his own body the list there is another one for a while, that of the black picture between two levels, till a window is opened:
   without the view in it, it says nothing (0.9.76: before, the mouse did not turn the view any more) */
#define ABOUT_THING 0xCE1C2012
static int Windows(void)
{
    BYTE *task = PTRAT(GAME(TASK), 0), *list = task ? PTRAT(task, 0xB0) : NULL;
    int n = task ? (int)U32AT(task, 0xA8) : 0, i, open = 0, ours = 0;
    BYTE *view = PTRAT(GAME(VIEW), 0);
    static DWORD told;
    DWORD mark = 0;
    for (i = 0; list && i < n && i < 64; i++)
    {
        BYTE *form = PTRAT(list, i * 8);
        if (!form || !form[0x79] || form[0x11B])
            continue;
        mark = mark * 31 + U32AT(form, 0xB8) + 1;
        if (form == view)
            ours = 1;
        else if (U32AT(form, 0xB8) != ABOUT_THING)
            open = 1;
    }
    if (g_tell && mark != told)
    {
        told = mark;
        Log("camera windows open=%d of %d", open, n);
        for (i = 0; list && i < n && i < 64; i++)
        {
            BYTE *form = PTRAT(list, i * 8);
            if (form && form[0x79] && !form[0x11B])
                Log("camera window %X%s size %d %d at %d %d", U32AT(form, 0xB8), form == view ? " the view" : "", U32AT(form, 0x28), U32AT(form, 0x2C), U32AT(form, 0x20), U32AT(form, 0x24));
        }
    }
    return open && ours;
}

/* a button of the mouse has gone down (the game tells a way of its own while the player chooses his keys, nobody otherwise) */
static void OnButton(void *of, WORD button)
{
    (void)of;
    if (button == MIDDLE)
        InterlockedIncrement(&g_middle);
}

/* whether the mouse is the view's now */
static int Mine(BYTE *who, BYTE *mouse)
{
    static int was, grips;
    HWND front = GetForegroundWindow(), own = *(HWND *)GAME(WINDOW);
    BYTE *mind = PTRAT(who, 0xD40), *drags = PTRAT(GAME(DRAGS), 0);
    int now = (int)U32AT(mouse, 0x40) & 1, clicked = InterlockedExchange(&g_middle, 0) & 1, free_;
    /* something of use within reach taken hold of: the hand goes over the screen till it is let go */
    if (now && !was)
        grips = !who[0x12FE] && mind && U32AT(mind, 0x30) == 4 && g_good;
    if (!now)
        grips = 0;
    was = now;
    /* (the dead have a menu of their own in the middle of the screen) */
    free_ = Windows() || Dead(who) || *GAME(TALK_OPEN);
    /* (a window has let the pointer loose already, and gives it back as it was) */
    if (clicked && !free_)
    {
        g_loose = !g_loose;
        if (g_tell)
            Log("camera pointer %s", g_loose ? "loose" : "caught");
    }
    return !free_ && !g_loose && !grips && !(front && front != own) && !(own && IsIconic(own)) && PTRAT(GAME(FOCUS), 0) == PTRAT(GAME(VIEW), 0) && *(int *)GAME(HALTED) <= 0 &&
           !(drags && (U32AT(drags, 8) & 0x5F100)) && !Down(KEY_LOOK) && !Down(KEY_TURN);
}

/* once a frame: in the place of the game's own turning of its camera */
static BYTE OnLooks(void)
{
    __try
    {
        BYTE *who = Whose(), *mouse = PTRAT(GAME(MOUSE), 0), *control = PTRAT(GAME(CONTROLLER), 0), *turns = control ? PTRAT(control, 0x48) : NULL;
        int x = 0, y = 0, middle_x = *(int *)GAME(WIDTH) / 2, middle_y = *(int *)GAME(HEIGHT) / 2, mine;
        InterlockedIncrement(&g_frame);
        g_looked = GetTickCount();
        if (!who || !mouse || !turns)
        {
            InterlockedExchange(&g_held, 0);
            InterlockedExchange(&g_middle, 0);
            __leave;
        }
        if (!PTRAT(GAME(BUTTON_TOLD), 0))
            PTRAT(GAME(BUTTON_TOLD), 0) = (BYTE *)OnButton;
        *GAME(LOOKS) = *GAME(LOOKS_TURNS) = 0;
        U32AT(GAME(KEYS), 0) &= ~0x300u;
        mine = Mine(who, mouse);
        if (mine)
        {
            if (g_held)
            {
                float by = F32AT(turns, 0x180);
                by = TURN_PER_POINT * (by > 0.05f && by < 20 ? by : 1);
                g_pointer(&x, &y);
                x -= middle_x;
                y -= middle_y;
                if (ViewOf(who) != VIEW_EYES)
                {
                    g_want = Turned(g_want - x * by);
                    g_pitch = Bound(g_pitch - y * by, -1.2f, 0.9f);
                }
                else if (g_carried)
                {
                    g_aside = Bound(g_aside - x * by, -0.9f, 0.9f);
                    g_lift = Bound(g_lift - y * by, -0.7f, 0.7f);
                    g_want = Turned(g_want - x * by);
                    g_now.wish_pitch = Bound(g_now.wish_pitch - y * by, -NECK_DOWN, NECK_UP);
                }
                else
                {
                    /* (not farther than half a turn: he would go round the other way) */
                    g_want = Turned(g_base + Bound(Turned(g_want - g_base) - x * by, -2.95f, 2.95f));
                    g_pitch = Bound(g_pitch - y * by, -NECK_DOWN, NECK_UP);
                }
            }
            InterlockedExchange(&g_held, 1);
            if (!x && !y)
                g_pointer(&x, &y), x -= middle_x, y -= middle_y;
            if (x || y)
                g_pointer_to(middle_x, middle_y);
            U32AT(mouse, 0x18) = middle_x;
            U32AT(mouse, 0x1C) = middle_y;
        }
        else
            InterlockedExchange(&g_held, 0);
        ((void (*)(void))GAME(0x11EB50))();
        return 0;
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        InterlockedExchange(&g_held, 0);
        Fault("mouse");
    }
    return g_looks();
}

/* with some of its windows open (the techniques, the powers) the game does not ask for its camera's turning at all: the pointer is the window's then */
static int Held(void) { return g_held && GetTickCount() - g_looked < 150; }

/* where the pointer is: in the middle while the mouse turns the view */
static void OnPointer(int *x, int *y)
{
    if (Held() && *(int *)GAME(0x4996B0) < 1)
    {
        *x = *(int *)GAME(WIDTH) / 2;
        *y = *(int *)GAME(HEIGHT) / 2;
        return;
    }
    g_pointer(x, y);
}

/* (the game puts it elsewhere when its own camera goes round him by itself) */
static void OnPointerTo(int x, int y)
{
    if (!Held())
        g_pointer_to(x, y);
}

/* what the pointer lies over, asked by the game itself once a frame: whether it is within his reach (FUN_10011e6f0, told by its answer in mind+0x30: 4 — it is) */
static char OnThingRay(BYTE *view, float x, float y, BYTE **hit, void *filter)
{
    char yes = g_thing_ray(view, x, y, hit, filter);
    if ((BYTE *)_ReturnAddress() == GAME(0x11E76C))
        g_under = yes ? *hit : NULL;
    return yes;
}

/* 1 — something can be done with it: a thing that can be taken or moved, a door, a lever, a chest, the dead; or somebody to talk to */
static int Good(BYTE *who)
{
    BYTE *mind = PTRAT(who, 0xD40), *node = g_under;
    int good;
    if (who[0x12FE])
        return 0;
    if (PlayTalks())
        return 1;
    if (!mind || U32AT(mind, 0x30) != 4 || !node)
        return 0;
    good = ((int (*)(BYTE *))GAME(0x118F80))(((BYTE * (*)(BYTE *)) GAME(0x4FCB0))(node));
    return good && good != 0x10;
}

static void Spot(float x0, float y0, float x1, float y1, BYTE light, BYTE clear)
{
    void (*point)(float, float) = (void (*)(float, float))GAME(0x1F98E0);
    ((void (*)(BYTE, BYTE, BYTE, BYTE))GAME(0x1F9AD0))(light, light, light, clear);
    point(x0, y0);
    point(x0, y1);
    point(x1, y1);
    point(x1, y0);
}

/* The last thing of a frame, over all the rest: the game's pointer. While the mouse turns the view there is none, only a dot where something can be done */
static void OnDrawn(void)
{
    if (!Held() || !Whose())
    {
        g_drawn();
        return;
    }
    __try
    {
        if (g_good)
        {
            float x = floorf(*(int *)GAME(WIDTH) / 2.0f), y = floorf(*(int *)GAME(HEIGHT) / 2.0f), r = max(1.0f, floorf(*(int *)GAME(UNIT) / 2.0f));
            ((void (*)(int))GAME(0x2143B0))(0);
            ((void (*)(int))GAME(0x2143B0))(1);
            ((void (*)(void))GAME(0x1F9840))();
            Spot(x - r - 1, y - r, x + r + 1, y + r, 0, 90);
            Spot(x - r, y - r - 1, x + r, y + r + 1, 0, 90);
            Spot(x - r, y - r, x + r, y + r, 235, 150);
            ((void (*)(void))GAME(0x1F9B50))();
        }
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Fault("dot");
    }
}

static __int64 OnWheel(BYTE *control, int by)
{
    if (!by || !Whose())
        return g_wheel(control, by);
    if (g_view == VIEW_BEHIND)
        g_far = Bound(g_far * powf(0.88f, by / 120.0f), 120, 700);
    return 3;
}

/* ------------------------------------------------------------------ what he looks at */

/* A point of the screen on a plane, as the game asks for it: at breast height for the way he looks and strikes, at the height of what is dragged. From up there every ray meets it; a level one does
   not, and one that rises meets it behind the camera: it ends before him then, over or under the plane */
static void OnPlane(float out[3], BYTE *view, int x, int y, const float plane[4])
{
    BYTE *from = (BYTE *)_ReturnAddress();
    __try
    {
        BYTE *who = Whose(), *camera = view ? PTRAT(view, 0x1C0) : NULL, *foe;
        float axes[12], ray[6], at[3] = {0}, way[3] = {0}, place[3], flat, reach, t, n, met;
        int i, k;
        if (!who || !camera || camera != g_put || view != PTRAT(GAME(VIEW), 0))
            __leave;
        /* (this is the thread of the world's steps: the game's camera is written anew several times to a frame meanwhile, and is not ours for a moment each time) */
        Axes(g_yaw, g_pitch, axes);
        memcpy(axes + 9, g_now.eye, 12);
        if (g_held)
            for (k = 0; k < 3; k++)
                at[k] = axes[9 + k], way[k] = -axes[6 + k];
        else
        {
            ((RayFn)GAME(0x8F460))(view, (float)x, (float)y, ray);
            for (k = 0; k < 3; k++)
                for (at[k] = axes[9 + k], i = 0; i < 3; i++)
                    at[k] += ray[i] * axes[3 * i + k], way[k] += ray[3 + i] * axes[3 * i + k];
            n = sqrtf(Dot(way, way));
            for (k = 0; k < 3; k++)
                way[k] /= n;
        }
        PlaceOf(who, place);
        n = Dot(way, plane);
        met = fabsf(n) > 1e-4f ? (plane[3] - Dot(at, plane)) / n : -1;     /* how far along the ray the plane is */
        flat = sqrtf(way[0] * way[0] + way[2] * way[2]);
        if (from == GAME(0xBFA6B))
        {
            /* which way he turns: as the view does, not to a point he may stand on, nor after a pointer let loose */
            float ahead[2] = {sinf(g_want), cosf(g_want)};
            t = met > 0 && g_held ? (at[0] + way[0] * met - place[0]) * ahead[0] + (at[2] + way[2] * met - place[2]) * ahead[1] : 1000;
            t = Bound(t, 60, 1000);
            out[0] = place[0] + ahead[0] * t;
            out[1] = plane[3];
            out[2] = place[2] + ahead[1] * t;
            return;
        }
        for (k = 0; k < 3; k++)
            place[k] -= at[k];
        reach = max(0, Dot(place, way)) + 170;
        foe = from == GAME(0xAE73E) ? PTRAT(who, 0xE38) : NULL;
        if (foe)
        {
            /* the blow goes as deep as he stands */
            PlaceOf(foe, place);
            for (k = 0; k < 3; k++)
                place[k] -= at[k];
            reach = Bound(Dot(place, way), 50, 600);
            met = -1;
        }
        t = met > 0 && met < reach ? met : reach;
        for (k = 0; k < 3; k++)
            out[k] = at[k] + way[k] * t;
        n = plane[3] - Dot(out, plane);
        for (k = 0; k < 3; k++)
            out[k] += plane[k] * n;
        return;
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Fault("plane");
    }
    g_plane(out, view, x, y, plane);
}

/* A place on the screen, for the words over somebody's head: from up there nothing is ever behind the camera, and the game does not ask. His own words, out of his eyes, are said in the middle,
   whoever speaks behind him — from that side */
static void OnToScreen(BYTE *view, float out[3], const float in[3])
{
    float at[3];
    memcpy(at, in, 12);
    g_to_screen(view, out, in);
    if (at[2] > -1 && g_put && view && PTRAT(view, 0x1C0) == g_put)
    {
        out[0] = (int)U32AT(view, 0x19C) * (Dot(at, at) < 70 * 70 ? 0.5f : at[0] > 0 ? 1.0f : 0);
        out[1] = (int)U32AT(view, 0x1A0) * 0.72f;
    }
}

/* ------------------------------------------------------------------ walking by the view */

/* 1 — he goes about, not in a fight, and the keys are his: W, A, S and D go by the view then */
static int Goes(BYTE *who) { return !who[0x12FE] && !(U32AT(who, 0xDF4) & 0xA00) && !*GAME(TALK_OPEN) && *(int *)GAME(HALTED) <= 0; }

/* Once a frame the game asks its keys whether he shall go: W goes ahead, S walks backwards, A and D only turn him. In our views each of the four goes; only out of the eyes S is backwards */
static void OnIntent(BYTE *control)
{
    BYTE *who = Whose(), *w = NULL, *s = NULL, had_w = 0, had_s = 0;
    int backwards;
    if (who && Goes(who))
    {
        w = &GAME(KEY_DOWN)[U32AT(GAME(KEY_W), 0) & 0xFF];
        s = &GAME(KEY_DOWN)[U32AT(GAME(KEY_S), 0) & 0xFF];
        had_w = *w;
        had_s = *s;
        backwards = had_s && !had_w && ViewOf(who) == VIEW_EYES;
        *w = !backwards && (had_w || had_s || Down(KEY_A) || Down(KEY_D));
        *s = (BYTE)backwards;
    }
    g_under = NULL;
    g_intent(control);
    if (w)
    {
        *w = had_w;
        *s = had_s;
    }
    __try
    {
        g_good = who && Good(who);
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        g_good = 0;
    }
}

#define TURNS_AT 0.75f      /* out of the eyes, standing: when the view is so far from his body's heading, he turns: 43 degrees; */
#define TURNS_BY 0.09f      /* … at the most so far with every step of the world, of which there are 83 in a second */

/* before every step of the world, outside of a fight */
static void OnExplore(BYTE *mind)
{
    static int turning;
    static float speed;
    BYTE *who = Whose(), runs = 0, sprints = 0;
    float *stick = (float *)GAME(STICK), kept[3];
    DWORD keys = 0;
    int ours = who && PTRAT(mind, 0x28) == who && Goes(who);
    if (ours)
    {
        float yaw = g_want, sine = sinf(yaw), cosine = cosf(yaw), ahead, aside, n;
        int eyes = ViewOf(who) == VIEW_EYES;
        keys = U32AT(GAME(KEYS), 0);
        memcpy(kept, stick, 12);
        runs = *GAME(STICK_RUNS);
        sprints = *GAME(STICK_SPRINTS);
        ahead = (float)((keys & 1) != 0) - (float)((keys & 4) != 0);
        aside = (float)((keys & 8) != 0) - (float)((keys & 2) != 0);
        if (ahead || aside)
        {
            if (eyes && ahead < 0)
                ahead = 1, aside = -aside;      /* backwards is the game's own way of it: he looks ahead */
            n = sqrtf(ahead * ahead + aside * aside);
            stick[0] = (sine * ahead - cosine * aside) / n;
            stick[1] = 0;
            stick[2] = (cosine * ahead + sine * aside) / n;
            /* at the pace the game goes by the mouse; Shift — as fast as he can, Alt, which means something only in a fight, — at a walk */
            *GAME(STICK_RUNS) = !(keys & 0x80);
            *GAME(STICK_SPRINTS) = (keys & 0x20) != 0;
            turning = 0;
        }
        else if (eyes && !who[0x12EA] && !(U32AT(who, 0xDF4) & 0x40204))
        {
            /* he stands and looks round: when it is too much for the neck, he turns after it, as fast as he has to, and all the way */
            float stands = F32AT(who, 0xAD4), by = Turned(yaw - stands), soon = by + g_hurry * 0.1f, wanted;
            /* (`soon`: how far it will be in a tenth of a second. The mouse is quicker than he: he begins at once then, and keeps up) */
            if (fabsf(by) > TURNS_AT || (fabsf(soon) > TURNS_AT && fabsf(by) > 0.15f))
                turning = 1;
            wanted = turning ? Bound(soon * 0.10f, -TURNS_BY, TURNS_BY) : 0;
            speed += Bound(wanted - speed, -0.015f, 0.015f);
            if (turning)
            {
                stands = Turned(stands + speed);
                F32AT(who, 0xAD4) = stands;
                F32AT(who, 0xA48) = sinf(stands);
                F32AT(who, 0xA4C) = 0;
                F32AT(who, 0xA50) = cosf(stands);
                turning = fabsf(by) > 0.06f || fabsf(g_hurry) > 0.3f;
            }
        }
        else
            speed = 0;
        U32AT(GAME(KEYS), 0) = keys & ~0xFu;
    }
    g_explore(mind);
    if (ours && g_neck)
    {
        /* Which way his chest goes: two fifths of the way from his body's heading to where he looks. The game lets it come there slowly, a fourth of a second behind: when he turns quickly after
           the view, the chest would still look where he comes from; and on his way it goes where the feet go: when he walks to the side (there is no such step, his body turns there) he would look
           over his shoulder */
        float stands = F32AT(who, 0xAD4), chest;
        if (who[0x12EA])
        {
            /* on his way his body comes after the view quicker than the game lets it: 200 degrees a second */
            float by = Turned(atan2f(F32AT(who, 0xA48), F32AT(who, 0xA50)) - stands);
            stands = F32AT(who, 0xAD4) = Turned(stands + Bound(by * 0.06f, -0.035f, 0.035f));
        }
        chest = stands + (g_carried ? 0 : Turned(g_yaw - stands) * CHEST_ASIDE);
        F32AT(who, 0xCFC) = sinf(chest);
        F32AT(who, 0xD00) = 0;
        F32AT(who, 0xD04) = cosf(chest);
    }
    if (ours)
    {
        memcpy(stick, kept, 12);
        *GAME(STICK_RUNS) = runs;
        *GAME(STICK_SPRINTS) = sprints;
        U32AT(GAME(KEYS), 0) = keys;
    }
}

/* Where his head turns, a part of the pose his body goes after (once in every step): the game turns it to what he looks at, by four fifths of the angle, not farther than 58 degrees from his body's
   heading and up and down by half. Out of his eyes: where the view looks. `how` — how much of it is his own will: it grows from nothing when he has got up */
static void OnNeck(BYTE *who, float *pose, const float *way, float how)
{
    if (g_neck && who == PTRAT(GAME(PLAYER), 0) && !(U32AT(who, 0xDF4) & NOT_HIS_OWN))
    {
        float look = g_carried ? g_want : g_yaw, high = g_carried ? 0 : g_pitch;    /* (thrown about he wants to look where he looked: g_yaw is where he does) */
        /* (his flesh comes some hundredths of a second after the pose: it is told where the view will be by then) */
        float own[3], ahead = Bound(g_turns * NECK_AFTER, -0.6f, 0.6f), aside = Bound(Turned(look + ahead - F32AT(who, 0xAD4)), -NECK_ASIDE, NECK_ASIDE), up = Bound(high * 0.7f, -HEAD_DOWN, HEAD_UP),
              *now = &F32AT(who, 0xD0C);
        ((void (*)(const float *, float *))GAME(0x1DC20))(pose, own);
        *now += Bound(aside - *now, -0.3f, 0.3f);
        ((void (*)(float *, float, float, float))GAME(0x1DAB0))(pose, own[0] * (1 - how) - up * how, own[1] * (1 - how) + *now * how, own[2] * (1 - how));
        return;
    }
    g_neck_own(who, pose, way, how);
}

/* ------------------------------------------------------------------ what is drawn */

/* a sector of the level is made ready for a picture: each thing of it has been told in which passes it is drawn. The head is left to those of the shadows */
static unsigned __int64 OnSector(BYTE *sector)
{
    unsigned __int64 answer;
    int n = g_hidden_count, i;
    __try
    {
        HideLook(sector);
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        HideLooked();
    }
    answer = g_sector(sector);
    HideLooked();
    if (n)
        __try
        {
            for (i = 0; i < n && i < HIDDEN; i++)
                if (g_hidden[i] && PTRAT(g_hidden[i], 0x130) == sector)
                    U32AT(g_hidden[i], 0xE0) &= ~0x1000001u;
        }
        __except (EXCEPTION_EXECUTE_HANDLER)
        {
            InterlockedExchange(&g_hidden_count, 0);
        }
    return answer;
}

/* which of the level's rooms are drawn: +0x318 of the room's sector, 1 — it is, 2 — what is seen through its doors, 0 — not. The game: those at hand (state 2) and their neighbours (1) through the
   doors. Wide: the neighbours whole, their own neighbours through the doors */
static void Draw(BYTE *level, int wide)
{
    BYTE *rooms = PTRAT(level, 0x20), *cells = PTRAT(level, 0x28);
    int n = (int)U32AT(level, 0x1C), i, k;
    for (i = 0; rooms && i < n && i < 4096; i++)
    {
        BYTE *room = rooms + (size_t)i * 0x54, *sector = PTRAT(room, 0x34);
        int state = (int)U32AT(room, 0x30);
        if (sector)
            U32AT(sector, 0x318) = state == 2 ? 1 : state == 1 ? wide ? 1 : 2 : 0;
    }
    for (i = 0; wide && rooms && cells && i < n && i < 4096; i++)
    {
        BYTE *room = rooms + (size_t)i * 0x54, *doors = PTRAT(room, 0x1C);
        int many = (int)U32AT(room, 0x18);
        for (k = 0; doors && U32AT(room, 0x30) == 1 && k < many && k < 256; k++)
        {
            int next = *(int *)(cells + (size_t)U32AT(doors, k * 8 + 4) * 4) - 1;
            BYTE *there = next >= 0 && next < n ? rooms + (size_t)next * 0x54 : NULL;
            if (there && PTRAT(there, 0x34) && U32AT(there, 0x30) == 0)
                U32AT(PTRAT(there, 0x34), 0x318) = 2;
        }
    }
}

static char OnRooms(BYTE *level, BYTE *settled)
{
    static int was;
    char answer = g_rooms(level, settled);
    __try
    {
        int wide = Whose() != NULL;
        if (wide || was)
            Draw(level, wide);
        was = wide;
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Fault("rooms");
    }
    /* (a level under the open sky: eck_open.c) */
    OpenRooms(level);
    return answer;
}

/* the black covers over the rooms he does not see into: seen from within they would lie before everything */
static unsigned __int64 OnCovers(BYTE *level) { return g_put ? 1 : g_covers(level); }

static void OnCoversDeep(BYTE *level)
{
    if (!g_put)
        g_covers_deep(level);
}

/* The ground is drawn sixteen times over, each a little nearer or farther (100 / the square of the way from the camera to him, of the depth's 2), and lies so with a soft edge against what stands
   on it: half a centimetre from 20 m with a near plane of 1 m, half a metre and more from his eyes with ours. The way is told as long as makes it half a centimetre again, 6 m from the camera */
static unsigned __int64 OnGround(BYTE *ground, BYTE *pass)
{
    unsigned __int64 answer;
    BYTE *target = g_put ? PTRAT(g_put, 0x1D8) : NULL;
    float was = 0, near_ = target ? F32AT(g_put, 0x1CC) : 0;
    int nearer = target && near_ > 0.1f && near_ < 50;
    if (nearer)
    {
        was = F32AT(target, 0x68);
        F32AT(target, 0x68) = F32AT(g_put, 0x68) - 600 * sqrtf(100 / near_);
    }
    FastEnter();
    answer = g_ground(ground, pass);
    FastLeave();
    if (nearer)
        F32AT(target, 0x68) = was;
    return answer;
}

/* all that is solid and near stands there: what lies far off and the sky go behind it (called by eck_hide.c) */
void CameraFar(BYTE *lens)
{
    if (!CameraDraws(lens) || !AirNow()->on)
        return;
    FarDraw(g_put);
    CameraSky((const float *)(g_put + 0x40));
}

/* what stands between him and the game's camera goes away, a roof over him too: with ours nothing does, whatever had gone comes back */
static void OnRoofs(BYTE *control)
{
    __try
    {
        BYTE *lens = PTRAT(control, 0x130);
        if (Whose() && g_put && lens && PTRAT(lens, 0x130))
        {
            static const float nowhere[3] = {1e7f, 1e7f, 1e7f}, up[3] = {0, 1, 0};
            ((BetweenFn)GAME(0x90710))(nowhere, up, nowhere, 0, PTRAT(lens, 0x130));
            return;
        }
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Fault("roofs");
    }
    g_roofs(control);
}

/* ------------------------------------------------------------------ the key, the way in */

void CameraSet(int view)
{
    if (!g_ready || view < VIEW_GAME || view >= VIEWS)
        return;
    InterlockedExchange(&g_view, view);
    g_loose = 0;
    if (g_tell)
        Log("camera view %d", view);
}

int CameraNext(void)
{
    if (!g_led)
        return -1;
    CameraSet((g_view + 1) % VIEWS);
    return g_view;
}

void CameraHook(void)
{
    if (!g_ready)
        return;
    g_sample = (SampleFn)Detour(0x94720, 6, (void *)OnSample);
    g_looks = (LooksFn)Detour(0x11EF40, 8, (void *)OnLooks);
    g_pointer = (PointerFn)Detour(0x22710, 7, (void *)OnPointer);
    g_pointer_to = (PointerToFn)Detour(0x22780, 5, (void *)OnPointerTo);
    g_wheel = (WheelFn)Detour(0x92790, 7, (void *)OnWheel);
    g_plane = (PlaneFn)Detour(0x8F530, 9, (void *)OnPlane);
    g_to_screen = (ToScreenFn)Detour(0x4C5F0, 5, (void *)OnToScreen);
    g_intent = (PlainFn)Detour(0x11F610, 5, (void *)OnIntent);
    g_explore = (PlainFn)Detour(0xBFEA0, 5, (void *)OnExplore);
    g_sector = (SectorFn)Detour(0x58CD0, 5, (void *)OnSector);
    g_rooms = (RoomsFn)Detour(0x143C20, 5, (void *)OnRooms);
    g_covers = (CoversFn)Detour(0x144610, 5, (void *)OnCovers);
    g_covers_deep = (PlainFn)Detour(0x1444A0, 8, (void *)OnCoversDeep);
    g_roofs = (PlainFn)Detour(0x90C00, 6, (void *)OnRoofs);
    g_ground = (GroundFn)Detour(0x1B8760, 5, (void *)OnGround);
    g_drawn = (DrawnFn)Detour(0x13E9C0, 5, (void *)OnDrawn);
    g_neck_own = (NeckFn)Detour(0x175BF0, 10, (void *)OnNeck);
    g_thing_ray = (ThingRayFn)Detour(0x8FB30, 12, (void *)OnThingRay);
    if (g_drawn && g_neck_own && g_thing_ray && g_sample && g_looks && g_pointer && g_pointer_to && g_wheel && g_plane && g_to_screen && g_intent && g_explore && g_sector && g_rooms && g_covers && g_covers_deep && g_roofs && g_ground && AirHooked())
        InterlockedExchange(&g_led, 1);
    if (!g_led)
    {
        const ULONG_PTR all[] = {(ULONG_PTR)g_sample, (ULONG_PTR)g_looks, (ULONG_PTR)g_pointer, (ULONG_PTR)g_pointer_to, (ULONG_PTR)g_wheel, (ULONG_PTR)g_plane, (ULONG_PTR)g_to_screen, (ULONG_PTR)g_intent, (ULONG_PTR)g_explore, (ULONG_PTR)g_sector, (ULONG_PTR)g_rooms, (ULONG_PTR)g_covers, (ULONG_PTR)g_covers_deep, (ULONG_PTR)g_roofs, (ULONG_PTR)g_ground, (ULONG_PTR)AirHooked(), (ULONG_PTR)g_drawn, (ULONG_PTR)g_thing_ray, (ULONG_PTR)g_neck_own};
        int i, missing = 0;
        for (i = 0; i < (int)(sizeof all / sizeof all[0]); i++)
            missing |= !all[i] << i;
        Log("camera off page=none missing=%X error=%u", missing, GetLastError());
    }
    else
        Log("camera on view=%ld", g_view);
}

int CameraDraws(BYTE *lens) { return g_put && lens && PTRAT(lens, 0x50) == g_put; }

int CameraReady(void) { return g_ready; }

int CameraStart(BYTE *image, int view, int tell)
{
    g_ready = PlacesRight(image, Places, sizeof Places / sizeof Places[0], "camera");
    g_view = g_ready && view > VIEW_GAME && view < VIEWS ? view : VIEW_GAME;
    g_tell = tell;
    return g_ready;
}
