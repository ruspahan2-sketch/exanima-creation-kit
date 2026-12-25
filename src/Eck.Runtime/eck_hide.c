/*
 * What stands behind something is not drawn, in the views from behind and out of the eyes (0.9.76, the user's points 70 and 75).
 *
 * The game looks at a level from above, there little hides anything, and all that is within the angle of the view is drawn. Along the ground a wall hides a street, a street a town: SEEN on the market of the
 * island: of 1760 pieces two thirds lay behind the houses, each with its lamps, its place among the calls of OpenGL, the grass of its cell.
 *
 * What is hidden the card says itself: when everything solid of a picture has been drawn, the boxes round all things within the angle are held against its depth, by one call that writes nothing into the
 * picture (their number comes into a list of the card's when a dot of a box is before what stands there). The answer is read when the next pictures are made, without waiting for it: what two answers in a row have not
 * seen is left out till one sees it again. A thing that has just come into the view, that is near, or that nobody has asked about for a while is drawn. The boxes are a little larger than the things: what comes
 * out from behind a corner is there in time.
 *
 * The grass. A cell of the ground, 6 m, has ten thousand triangles of it, and the game draws all of them as far as the haze goes: nearly half of all triangles on the beach of the island. In a cell the small
 * tufts come first and the tall ones last (FUN_1001b2ea0 puts them so), so past 15 m the first of the list are left out, more and more of them, till at 70 m none is left: there a tuft is two dots high,
 * and the ground under it has its colour.
 *
 * It needs OpenGL 4.5 (all cards since 2010 with a driver of today); without it everything is drawn as before.
 */
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <gl/GL.h>
#include <math.h>
#include <stdlib.h>
#include <string.h>
#include "eck_game.h"
#include "eck_camera.h"
#include "eck_open.h"
#include "eck_ceiling.h"
#include "eck_fast.h"
#include "eck_hide.h"
#include "eck_shade.h"

#define PICTURE_AT 0x49ACD0     /* the place of the first of the pictures drawn side by side */
#define PICTURE_ALL 0x49AF10    /* what makes a place of the level one of the picture, for each of them */
#define PICTURE_FIRST 0x49CA10  /* the number of the first of those that are drawn now */
#define VIEW 0x4EFC90           /* +0x19C, +0x1A0 its size, +0x1A8 the lens (+0xB4 - how much it brings near), +0x1C0 the camera (+0x40 its axes, +0x64 its place) */
#define FRAMES 0x499840         /* the clock of the frames */

/* of a thing: its box in its own space (the middle, half the size), the middle in the level's, the radius, what makes the one of the other */
#define MIDDLE 0x10
#define MIDDLE_THERE 0x20
#define HALF 0x30
#define WAY 0xA0
#define A_CELL 0x3248D0         /* the class of a cell of the ground: grass stands on it */

typedef char GLchar;
typedef ptrdiff_t GLsizeiptr, GLintptr;
typedef struct __GLsync *GLsync;
typedef unsigned __int64 GLuint64;
#define GL_FRAGMENT_SHADER 0x8B30
#define GL_VERTEX_SHADER 0x8B31
#define GL_LINK_STATUS 0x8B82
#define GL_SHADER_STORAGE_BUFFER 0x90D2
#define GL_BUFFER_UPDATE_BARRIER_BIT 0x0200
#define GL_SYNC_GPU_COMMANDS_COMPLETE 0x9117
#define GL_ALREADY_SIGNALED 0x911A
#define GL_CONDITION_SATISFIED 0x911C
#define GL_DYNAMIC_STORAGE_BIT 0x0100
#define GL_MAP_PERSISTENT_BIT 0x0040
#define GL_MAP_COHERENT_BIT 0x0080
#define GL_MAP_READ_BIT 0x0001

#define NEW(F) \
    F(GLuint, CreateShader, (GLenum)) F(void, ShaderSource, (GLuint, GLsizei, const GLchar *const *, const GLint *)) F(void, CompileShader, (GLuint)) F(void, DeleteShader, (GLuint)) F(GLuint, CreateProgram, (void)) \
    F(void, AttachShader, (GLuint, GLuint)) F(void, LinkProgram, (GLuint)) F(void, GetProgramiv, (GLuint, GLenum, GLint *)) F(void, GetProgramInfoLog, (GLuint, GLsizei, GLsizei *, GLchar *)) F(void, UseProgram, (GLuint)) \
    F(GLint, GetUniformLocation, (GLuint, const GLchar *)) F(void, UniformMatrix4fv, (GLint, GLsizei, GLboolean, const GLfloat *)) F(void, Uniform3fv, (GLint, GLsizei, const GLfloat *)) F(void, Uniform1ui, (GLint, GLuint)) \
    F(void, CreateBuffers, (GLsizei, GLuint *)) F(void, NamedBufferStorage, (GLuint, GLsizeiptr, const void *, GLbitfield)) F(void, NamedBufferSubData, (GLuint, GLintptr, GLsizeiptr, const void *)) \
    F(void, CopyNamedBufferSubData, (GLuint, GLuint, GLintptr, GLintptr, GLsizeiptr)) F(void *, MapNamedBufferRange, (GLuint, GLintptr, GLsizeiptr, GLbitfield)) F(void, BindBufferBase, (GLenum, GLuint, GLuint)) \
    F(void, MemoryBarrier, (GLbitfield)) F(GLsync, FenceSync, (GLenum, GLbitfield)) F(GLenum, ClientWaitSync, (GLsync, GLbitfield, GLuint64)) F(void, DeleteSync, (GLsync)) \
    F(void, CreateVertexArrays, (GLsizei, GLuint *)) F(void, BindVertexArray, (GLuint)) F(void, DrawArraysInstanced, (GLenum, GLint, GLsizei, GLsizei))
#define OLD(F) \
    F(void, DepthMask, (GLboolean)) F(void, ColorMask, (GLboolean, GLboolean, GLboolean, GLboolean)) F(void, Viewport, (GLint, GLint, GLsizei, GLsizei)) F(GLenum, GetError, (void))
#define DECLARE(type, name, args) static type(APIENTRY *p##name) args;
NEW(DECLARE)
OLD(DECLARE)

static int Functions(void)
{
    HMODULE gl = GetModuleHandleW(L"opengl32.dll");
    PROC(WINAPI *of)(LPCSTR);
    if (!gl || (of = (PROC(WINAPI *)(LPCSTR))GetProcAddress(gl, "wglGetProcAddress")) == NULL)
        return 0;
#define TAKE(type, name, args) \
    if ((p##name = (type(APIENTRY *) args)of("gl" #name)) == NULL) \
        return 0;
#define TAKE_OLD(type, name, args) \
    if ((p##name = (type(APIENTRY *) args)GetProcAddress(gl, "gl" #name)) == NULL) \
        return 0;
    NEW(TAKE)
    OLD(TAKE_OLD)
    return 1;
}

/* the sides of a box that look at the camera, each in both turns: whether the game leaves out one of them now does not matter */
static const char Vertex[] =
    "#version 450 compatibility\n"
    "struct Box { vec4 middle, side[3]; };\n"
    "layout(std430, binding = 6) readonly buffer Boxes { Box box[]; };\n"
    "uniform mat4 uAll; uniform vec3 uEye;\n"
    "flat out int which;\n"
    "void main() {\n"
    "    const int corner[12] = int[](0, 1, 2, 2, 1, 3, 0, 2, 1, 2, 3, 1);\n"
    "    int face = gl_VertexID / 12, c = corner[gl_VertexID % 12], axis = face / 2;\n"
    "    vec3 out_ = box[gl_InstanceID].side[axis].xyz * ((face & 1) == 0 ? 1.0 : -1.0), at = box[gl_InstanceID].middle.xyz + out_;\n"
    "    vec3 u = box[gl_InstanceID].side[(axis + 1) % 3].xyz, w = box[gl_InstanceID].side[(axis + 2) % 3].xyz;\n"
    "    which = gl_InstanceID;\n"
    "    gl_Position = dot(uEye - at, out_) <= 0.0 ? vec4(2.0, 2.0, 2.0, 1.0) : uAll * vec4(at + u * ((c & 1) == 0 ? -1.0 : 1.0) + w * ((c & 2) == 0 ? -1.0 : 1.0), 1.0);\n"
    "}\n";
static const char Fragment[] =
    "#version 450 compatibility\n"
    "layout(early_fragment_tests) in;\n"
    "layout(std430, binding = 7) buffer Seen { uint seen[]; };\n"
    "uniform uint uStamp; flat in int which;\n"
    "void main() { seen[which] = uStamp; }\n";

/* ------------------------------------------------------------------ what is known of a thing */

#define MOST 4096               /* things asked about in one picture */
#define KNOWN 0x10000           /* a power of two */
#define RINGS 4                 /* pictures whose answers may be on their way */
typedef struct { float middle[4], side[3][4]; } Box;
typedef struct { BYTE *thing; unsigned told; BYTE missed; } Known;
static Known *g_known;
static int g_known_count;
static Box *g_boxes;
static int g_count;                             /* of the picture that is being put together */
static unsigned g_which[RINGS][MOST];           /* whom the boxes of a picture are of; the highest bit: a part of it may lie beside the picture */
#define BESIDE 0x80000000u
static struct { float eye[3], axes[9], tan[2], cos[2]; } g_look;
static int g_counts[RINGS];
static unsigned g_stamps[RINGS];
static GLsync g_waits[RINGS];
static int g_ring;
static unsigned g_picture = 100;                /* its number */

static int g_ready;                             /* 1 - the program is there, -1 - it cannot be */
static volatile LONG g_on = 1;                  /* (a test turns it by hand: its place is in the log) */
static GLuint g_program, g_empty, g_box_buffer, g_seen_buffer, g_answer_buffers[RINGS];
static const volatile GLuint *g_answers[RINGS];
static GLint g_all, g_eye, g_stamp;
static LONG g_asked, g_left_out;

static int Ready(void)
{
    const char *text;
    char words[300] = "";
    GLuint shader;
    GLint right = 0;
    int i;
    if (g_ready)
        return g_ready > 0;
    g_ready = -1;
    if (!Functions())
    {
        Log("hide off reason=old-opengl");
        return 0;
    }
    g_program = pCreateProgram();
    for (i = 0; i < 2; i++)
    {
        shader = pCreateShader(i ? GL_FRAGMENT_SHADER : GL_VERTEX_SHADER);
        text = i ? Fragment : Vertex;
        pShaderSource(shader, 1, &text, NULL);
        pCompileShader(shader);
        pAttachShader(g_program, shader);
        pDeleteShader(shader);
    }
    pLinkProgram(g_program);
    pGetProgramiv(g_program, GL_LINK_STATUS, &right);
    if (!right)
    {
        pGetProgramInfoLog(g_program, sizeof words - 1, NULL, words);
        Log("hide off reason=%s", words);
        return 0;
    }
    g_all = pGetUniformLocation(g_program, "uAll");
    g_eye = pGetUniformLocation(g_program, "uEye");
    g_stamp = pGetUniformLocation(g_program, "uStamp");
    for (i = 0; i < 8 && pGetError(); i++)
        ;
    pCreateVertexArrays(1, &g_empty);
    pCreateBuffers(1, &g_box_buffer);
    pNamedBufferStorage(g_box_buffer, MOST * sizeof(Box), NULL, GL_DYNAMIC_STORAGE_BIT);
    pCreateBuffers(1, &g_seen_buffer);
    pNamedBufferStorage(g_seen_buffer, MOST * 4, NULL, 0);
    pCreateBuffers(RINGS, g_answer_buffers);
    for (i = 0; i < RINGS; i++)
    {
        pNamedBufferStorage(g_answer_buffers[i], MOST * 4, NULL, GL_MAP_READ_BIT | GL_MAP_PERSISTENT_BIT | GL_MAP_COHERENT_BIT);
        g_answers[i] = (const volatile GLuint *)pMapNamedBufferRange(g_answer_buffers[i], 0, MOST * 4, GL_MAP_READ_BIT | GL_MAP_PERSISTENT_BIT | GL_MAP_COHERENT_BIT);
        if (!g_answers[i])
        {
            Log("hide off reason=no-memory");
            return 0;
        }
    }
    g_known = (Known *)calloc(KNOWN, sizeof(Known));
    g_boxes = (Box *)malloc(MOST * sizeof(Box));
    if (!g_known || !g_boxes || pGetError())
    {
        Log("hide off reason=no-room");
        return 0;
    }
    g_ready = 1;
    Log("hide on turn=%p", (void *)&g_on);
    return 1;
}

/* the answers that have come */
static void Answers(void)
{
    int r, i;
    for (r = 0; r < RINGS; r++)
        if (g_waits[r])
        {
            GLenum there = pClientWaitSync(g_waits[r], 0, 0);
            if (there != GL_ALREADY_SIGNALED && there != GL_CONDITION_SATISFIED)
                continue;
            pDeleteSync(g_waits[r]);
            g_waits[r] = NULL;
            for (i = 0; i < g_counts[r]; i++)
            {
                Known *k = &g_known[g_which[r][i] & ~BESIDE];
                if ((int)(g_stamps[r] - k->told) < 0)
                    continue;
                /* (nothing says that what cannot be seen of a thing at the edge will be hidden too when he turns) */
                k->missed = g_which[r][i] & BESIDE || g_answers[r][i] == g_stamps[r] ? 0 : (BYTE)min(200, k->missed + 1);
                k->told = g_stamps[r];
            }
        }
}

/* round the thing; its own box when that is where its middle is said to be, else the ball */
static void BoxOf(const BYTE *thing, float away, Box *b)
{
    const float *middle = (const float *)(thing + MIDDLE), *there = (const float *)(thing + MIDDLE_THERE), *half = (const float *)(thing + HALF), *way = (const float *)(thing + WAY);
    float round_ = there[3], more = 6 + away * 0.004f, off = 0;
    int cell = *(const ULONG_PTR *)thing == (ULONG_PTR)GAME(A_CELL), i, k;
    for (k = 0; k < 3; k++)
    {
        b->middle[k] = middle[0] * way[k] + middle[1] * way[4 + k] + middle[2] * way[8 + k] + way[12 + k];
        off += fabsf(b->middle[k] - there[k]);
    }
    b->middle[3] = 0;
    for (i = 0; i < 3; i++)
    {
        const float *axis = way + i * 4;
        float length = sqrtf(axis[0] * axis[0] + axis[1] * axis[1] + axis[2] * axis[2]);
        if (!(length > 1e-3f) || !(half[i] >= 0) || off > 5 + round_ * 0.1f)
            break;
        length = half[i] + (more + (cell && i == 1 ? 60 : 0)) / length;
        for (k = 0; k < 3; k++)
            b->side[i][k] = axis[k] * length;
        b->side[i][3] = 0;
    }
    if (i < 3)
    {
        memset(b->side, 0, sizeof b->side);
        for (i = 0; i < 3; i++)
            b->middle[i] = there[i], b->side[i][i] = round_ + more;
    }
}

/* is the ball whole within the picture */
static int Whole(float x, float y, float z, float round_)
{
    const float *a = g_look.axes;
    float ahead = -(x * a[6] + y * a[7] + z * a[8]);
    return (ahead * g_look.tan[0] - fabsf(x * a[0] + y * a[1] + z * a[2])) * g_look.cos[0] > round_ && (ahead * g_look.tan[1] - fabsf(x * a[3] + y * a[4] + z * a[5])) * g_look.cos[1] > round_;
}

/* is the thing behind something, as far as is known; it is asked about for the next pictures. For one within the angle of the view: ball - its middle and its radius */
static int Hidden(const BYTE *thing, const float *ball)
{
    float x = ball[0] - g_look.eye[0], y = ball[1] - g_look.eye[1], z = ball[2] - g_look.eye[2], away = sqrtf(x * x + y * y + z * z);
    unsigned at, tries;
    Known *k;
    int fresh, hidden;
    if (g_ready < 1 || !g_on || away < ball[3] + 250 || !(away < 1e6f))
        return 0;
    at = (unsigned)(((ULONG_PTR)thing >> 4) * 0x9E3779B97F4A7C15ULL >> 40) & (KNOWN - 1);
    for (tries = 0; g_known[at].thing && g_known[at].thing != thing; at = (at + 1) & (KNOWN - 1))
        if (++tries > 64)
            return 0;
    k = &g_known[at];
    if (!k->thing)
    {
        if (g_known_count > KNOWN / 2)
            return 0;
        g_known_count++;
        k->thing = (BYTE *)thing;
        k->told = g_picture - 1000;
    }
    fresh = g_picture - k->told < 12;
    if (!fresh)
        k->missed = 0;
    hidden = fresh && k->missed > 1;
    /* one that is seen is asked about now and then, the others every time */
    if (g_count < MOST && (hidden || k->missed || !fresh || !((at + g_picture) & 3)))
    {
        BoxOf(thing, away, &g_boxes[g_count]);
        g_which[g_ring][g_count++] = Whole(x, y, z, ball[3] + 20 + away * 0.01f) ? at : at | BESIDE;
    }
    g_asked++;
    g_left_out += hidden;
    return hidden;
}

/* another level, another view: nothing is known */
static void Forget(void)
{
    memset(g_known, 0, KNOWN * sizeof(Known));
    g_known_count = g_count = 0;
    memset(g_counts, 0, sizeof g_counts);
}

/* before the things of a picture are looked through */
static void Begin(BYTE *view)
{
    BYTE *camera = PTRAT(view, 0x1C0), *lens = PTRAT(view, 0x1A8);
    const float *eye = (const float *)(camera + 0x64);
    float x = eye[0] - g_look.eye[0], y = eye[1] - g_look.eye[1], z = eye[2] - g_look.eye[2];
    if (!Ready())
        return;
    Answers();
    g_count = 0;
    /* (a step of one frame is not so long: he looks from elsewhere now) */
    if (!(x * x + y * y + z * z < 150 * 150) || g_known_count > KNOWN / 2 - 200)
        Forget();
    memcpy(g_look.eye, eye, 12);
    memcpy(g_look.axes, camera + 0x40, 36);
    g_look.tan[1] = lens && F32AT(lens, 0xB4) > 0.1f ? 1 / F32AT(lens, 0xB4) : 1;
    g_look.tan[0] = g_look.tan[1] * U32AT(view, 0x19C) / max(1, U32AT(view, 0x1A0));
    g_look.cos[0] = 1 / sqrtf(1 + g_look.tan[0] * g_look.tan[0]);
    g_look.cos[1] = 1 / sqrtf(1 + g_look.tan[1] * g_look.tan[1]);
}

/* everything solid of the picture has been drawn: the boxes are held against it. In the thread that draws, into the first of the pictures side by side */
static void Ask(void)
{
    static unsigned told;
    const int *place = (const int *)GAME(PICTURE_AT);
    if (g_ready < 1 || !g_count)
        return;
    g_picture++;
    if (g_picture % 600 == 0 && told < 20)
    {
        told++;
        Log("hide within=%ld hidden=%ld a frame", g_asked / 600, g_left_out / 600);
    }
    if (g_picture % 600 == 0)
        g_asked = g_left_out = 0;
    if (g_waits[g_ring])
    {
        /* (the card is far behind: nothing more is asked of it) */
        g_count = 0;
        return;
    }
    pNamedBufferSubData(g_box_buffer, 0, g_count * sizeof(Box), g_boxes);
    pBindBufferBase(GL_SHADER_STORAGE_BUFFER, 6, g_box_buffer);
    pBindBufferBase(GL_SHADER_STORAGE_BUFFER, 7, g_seen_buffer);
    pUseProgram(g_program);
    pBindVertexArray(g_empty);
    pUniformMatrix4fv(g_all, 1, 0, (const float *)GAME(PICTURE_ALL));
    pUniform3fv(g_eye, 1, g_look.eye);
    pUniform1ui(g_stamp, g_picture);
    pDepthMask(0);
    pColorMask(0, 0, 0, 0);
    pViewport(place[0], place[1], place[2], place[3]);
    pDrawArraysInstanced(GL_TRIANGLES, 0, 72, g_count);
    pColorMask(1, 1, 1, 1);
    pDepthMask(1);
    pBindVertexArray(0);
    pUseProgram(FastProgram());
    FastAfter();
    pMemoryBarrier(GL_BUFFER_UPDATE_BARRIER_BIT);
    pCopyNamedBufferSubData(g_seen_buffer, g_answer_buffers[g_ring], 0, 0, g_count * 4);
    g_waits[g_ring] = pFenceSync(GL_SYNC_GPU_COMMANDS_COMPLETE, 0);
    g_counts[g_ring] = g_count;
    g_stamps[g_ring] = g_picture;
    g_ring = (g_ring + 1) % RINGS;
    g_count = 0;
}

/* ------------------------------------------------------------------ the game's places */

/* the lists of the tufts of the cells in sight, and how much of each is drawn */
#define TUFTS 0x480                     /* of a cell: how many corners, then which */
#define LISTS 4096                      /* a power of two */
static struct { const void *at; float keep; unsigned picture; } g_grass[LISTS];
static unsigned ListAt(const void *at) { return (unsigned)(((ULONG_PTR)at >> 4) * 0x9E3779B97F4A7C15ULL >> 40) & (LISTS - 1); }

static void Grass(const BYTE *cell, const float *ball)
{
    const int *list = (const int *)PTRAT(cell, TUFTS);
    float x = ball[0] - g_look.eye[0], z = ball[2] - g_look.eye[2], away = sqrtf(x * x + z * z), left = min(1, max(0, 1 - (away - 1500) / 5500));
    unsigned k, tries, to;
    if (!list)
        return;
    for (k = to = ListAt(list + 1), tries = 0; tries < 8; k = (k + 1) & (LISTS - 1), tries++)
        if (g_grass[k].at == list + 1 || !g_grass[k].at || g_picture - g_grass[k].picture > 600)
        {
            to = k;
            break;
        }
    g_grass[to].at = list + 1;
    g_grass[to].keep = left * left;
    g_grass[to].picture = g_picture;
}

/* how much of a list of tufts is drawn in a view along the ground: 1 - all of it */
float HideGrass(const void *at)
{
    unsigned k, tries;
    if (CameraView() == VIEW_GAME || !g_on)
        return 1;
    for (k = ListAt(at), tries = 0; tries < 8 && g_grass[k].at; k = (k + 1) & (LISTS - 1), tries++)
        if (g_grass[k].at == at)
            return g_picture - g_grass[k].picture > 3 ? 1 : g_grass[k].keep;
    return 1;
}

/* in the place of two calls within FUN_100058cd0 and FUN_100058ac0 that ask whether a thing is within the angle of the view (FUN_100079e60); after the room's own */
#define INSIDE 0x79E60
typedef char (*InsideFn)(void *volume, const float *ball);
static int g_along;             /* the things of a part of the level are looked through now, for one of the views along the ground */
static int g_tops;              /* and the rooms have tops there (eck_ceiling.c): the game's own view, from above, must not see them, nor the lamps */

static char InView(void *volume, const float *ball)
{
    if (CeilingOut((const BYTE *)ball - MIDDLE_THERE, g_tops))
        return 0;
    if (!g_along)
        return ((InsideFn)GAME(INSIDE))(volume, ball);
    ShadeSees((BYTE *)ball - MIDDLE_THERE);
    if (OpenBehind(ball) || !((InsideFn)GAME(INSIDE))(volume, ball))
        return 0;
    __try
    {
        const BYTE *thing = (const BYTE *)ball - MIDDLE_THERE;
        if (*(const ULONG_PTR *)thing == (ULONG_PTR)GAME(A_CELL))
            Grass(thing, ball);
        return !Hidden(thing, ball);
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        return 1;
    }
}

/* eck_camera.c: round the game's look through a part of the level */
void HideLook(BYTE *sector)
{
    static DWORD frame;
    g_along = OpenLook(sector);
    g_tops = g_along && CeilingSeen(sector);
    if (g_along && frame != *(volatile DWORD *)GAME(FRAMES))
    {
        frame = *(volatile DWORD *)GAME(FRAMES);
        Begin(PTRAT(GAME(VIEW), 0));
    }
}

void HideLooked(void) { g_along = g_tops = 0; }

int HideReady(void) { return g_ready > 0; }

static int g_asks;
int HideTops(void) { return g_asks; }

/* after all that is solid the game calls a function of its environment that does nothing (FUN_10007cb70), as it does after it has wiped the picture (eck_camera_sky.c) */
typedef void (*SolidFn)(BYTE *env, BYTE *lens);
static volatile SolidFn g_solid;
static void OnSolid(BYTE *env, BYTE *lens)
{
    __try
    {
        if (CameraDraws(lens) && *(int *)GAME(PICTURE_FIRST) == 0)
            Ask();
        CameraFar(lens);
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        if (g_ready > 0)
            Log("hide off reason=fault");
        g_ready = -1;
    }
    if (g_solid)
        g_solid(env, lens);
}

int HideSolid(void) { return g_solid != NULL; }

static const Site Places[] = {
    {"InViewDoors", 0x58C71, 24, "E8 EA 11 02 00 84 C0 74 1E 41 8B 86 E0 00 00 00 25 FF FF FF EF 0D 01 00"},
    {"InView", 0x58EF2, 24, "E8 69 0F 02 00 84 C0 74 0D 81 8E E0 00 00 00 01 00 00 01 EB 05 90 39 FB"},
    {"Inside", INSIDE, 24, "55 48 89 E5 48 8D 64 24 80 48 89 5D A8 48 89 75 B0 48 89 4D F0 48 89 55 F8"},
    {"Solid", 0x7CB70, 24, "48 83 B9 00 02 00 00 00 74 0A 80 B9 D2 02 00 00 00 0F 1F 00 C3 00 00 00"},
};

void HideStart(BYTE *image)
{
    if (!CameraReady() || !PlacesRight(image, Places, sizeof Places / sizeof Places[0], "hide"))
        return;
    g_solid = (SolidFn)Detour(0x7CB70, 8, (void *)OnSolid);
    g_asks = g_solid && Lead(0x58C71, INSIDE, (void *)InView) && Lead(0x58EF2, INSIDE, (void *)InView);
    if (!g_asks)
        Log("hide off reason=no-page");
}
