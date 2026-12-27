/*
 * The same picture with less work (0.9.76, the user's points 70 and 75).
 *
 * SEEN, counted at the calls of OpenGL (research/scripts/gamebox/glstat.c), on the island at 1920 x 1080 out of the eyes: 7100 calls and 10.5 million triangles a frame, 32 ms. Two habits of the game make
 * the most of it, and neither has to do with the island:
 *
 * 1. The indices of every mesh lie in the game's own memory (FUN_10006b600 can make a buffer for them, nobody asks it to) and go over the bus with every call. Here they are put on the card at the first
 *    call and drawn from there: 32 -> 22 ms.
 * 2. For smooth edges a picture is drawn several times, each a part of a pixel beside the others (Supersample 4: eight times), four of them side by side in one frame buffer: for every piece the place of the
 *    picture, its matrices and its number are set four times and it is drawn four times (FUN_1001ffba0 - things, FUN_1001b8760 - the ground, FUN_1001b42a0 - its grass). Here the four are gathered and drawn
 *    by one call as four instances: the vertex shader of the game gets its matrices and the picture it goes into by the number of the instance.
 *
 * 3. When a frame of a view from behind or out of the eyes still takes longer than the screen gives it, four pictures are laid over one another instead of eight (or more), till there is time for all again:
 *    the edges are a little less smooth, everything else stays (SEEN side by side; the setting itself, one step lower, changes the light too).
 *
 * Otherwise nothing of the picture changes, and nothing is asked of the game: it goes on calling OpenGL as it does, by its own table of functions (0x498610 …), in which some now lead here. What it sets for the next
 * call - the place, the matrices, the number of the picture - is kept until the call comes. The shaders are changed as they go to the driver: only the one vertex shader with "uniform mat4 ObjMat[2]" and what
 * reads "uniform int PassIdx"; when the driver does not take one of them, that program is made of the game's own text, and when it cannot choose the picture in a vertex shader at all, only 1. stays.
 *
 * (Its third habit, to say of every piece anew where in which buffer its corners, normals and the rest lie, costs no more than a name for all of that: tried, measured, taken out again.)
 *
 * A file eck_fast.txt beside the exe turns parts of it off: the sum of 1, 2 and 4 for those that stay.
 */
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <gl/GL.h>
#include <intrin.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include "eck_game.h"
#include "eck_camera.h"
#include "eck_fast.h"
#include "eck_hide.h"
#include "eck_air.h"
#include "eck_deep.h"
#include "eck_open.h"

#define PICTURES 0x49ACB0       /* how many are drawn side by side, less one */

typedef char GLchar;
typedef ptrdiff_t GLsizeiptr;
#define GL_ELEMENT_ARRAY_BUFFER 0x8893
#define GL_COPY_WRITE_BUFFER 0x8F37
#define GL_STATIC_DRAW 0x88E4
#define GL_FRAGMENT_SHADER 0x8B30
#define GL_VERTEX_SHADER 0x8B31
#define GL_SHADER_TYPE 0x8B4F
#define GL_COMPILE_STATUS 0x8B81
#define GL_LINK_STATUS 0x8B82
#define GL_CURRENT_PROGRAM 0x8B8D

/* the game's table of the functions: their places, those that lead here */
#define TABLE(F) \
    F(void, Viewport, 0x498610, (GLint, GLint, GLsizei, GLsizei)) F(void, DrawArrays, 0x498910, (GLenum, GLint, GLsizei)) F(void, DrawElements, 0x498920, (GLenum, GLsizei, GLenum, const void *)) \
    F(void, DrawRangeElements, 0x4989F0, (GLenum, GLuint, GLuint, GLsizei, GLenum, const void *)) F(void, MultiDrawArrays, 0x498AD0, (GLenum, const GLint *, const GLsizei *, GLsizei)) \
    F(void, MultiDrawElements, 0x498AE0, (GLenum, const GLsizei *, GLenum, const void *const *, GLsizei)) F(void, DrawElementsInstanced, 0x4991A0, (GLenum, GLsizei, GLenum, const void *, GLsizei)) \
    F(void, UseProgram, 0x498E80, (GLuint)) F(void, Uniform1i, 0x498ED0, (GLint, GLint)) F(void, UniformMatrix4fv, 0x498FB0, (GLint, GLsizei, GLboolean, const GLfloat *)) \
    F(void, GetIntegerv, 0x4987F0, (GLenum, GLint *)) F(BOOL, SwapBuffers, 0x498900, (HDC)) \
    F(void, LinkProgram, 0x498E60, (GLuint)) F(void, DeleteProgram, 0x498D00, (GLuint)) F(void, ShaderSource, 0x498E70, (GLuint, GLsizei, const GLchar *const *, const GLint *))
/* those that are only used */
#define USED(F) \
    F(void, BindBuffer, 0x498BB0, (GLenum, GLuint)) F(void, DeleteBuffers, 0x498BC0, (GLsizei, const GLuint *)) F(void, GenBuffers, 0x498BD0, (GLsizei, GLuint *)) \
    F(void, BufferData, 0x498BF0, (GLenum, GLsizeiptr, const void *, GLenum)) F(void, CompileShader, 0x498CD0, (GLuint)) F(GLuint, CreateShader, 0x498CF0, (GLenum)) F(void, DeleteShader, 0x498D10, (GLuint)) \
    F(void, GetAttachedShaders, 0x498D70, (GLuint, GLsizei, GLsizei *, GLuint *)) F(void, GetProgramiv, 0x498D90, (GLuint, GLenum, GLint *)) F(void, GetShaderiv, 0x498DB0, (GLuint, GLenum, GLint *)) \
    F(void, GetShaderInfoLog, 0x498DC0, (GLuint, GLsizei, GLsizei *, GLchar *)) F(void, GetProgramInfoLog, 0x498DA0, (GLuint, GLsizei, GLsizei *, GLchar *)) \
    F(GLint, GetUniformLocation, 0x498DE0, (GLuint, const GLchar *)) F(GLenum, GetError, 0x498810, (void)) F(void, GenQueries, 0x498B30, (GLsizei, GLuint *))
#define DECLARE(type, name, at, args) static type(APIENTRY *p##name) args;
TABLE(DECLARE)
USED(DECLARE)
static void(APIENTRY *pViewportArrayv)(GLuint, GLsizei, const GLfloat *);

static const Site Ground[] = {{"GroundCells", 0x1B8760, 24, "53 57 56 41 54 41 55 41 56 41 57 48 8D A4 24 90 FE FF FF 66 0F 7F B4 24"}};
static const Site Places[] = {
    {"OnePiece", 0x1FFBA0, 24, "53 57 56 41 54 41 55 41 56 41 57 48 8D 64 24 90 66 0F 7F 74 24 50 66 44"},
    {"Grass", 0x1B42A0, 24, "53 57 56 41 54 41 55 41 56 41 57 48 8D 64 24 80 48 89 4C 24 50 48 89 D6"},
    {"GrassShade", 0x1B4950, 24, "53 57 56 41 54 41 55 41 56 41 57 48 8D A4 24 A0 FE FF FF 48 89 8C 24 48"},
    {"MeshGone", 0x6B420, 24, "55 48 89 E5 48 8D 64 24 D0 48 89 4D F8 90 48 8B 45 F8 48 8D 48 08 E8 55"},
};

static volatile LONG g_on = 7;          /* 1 - the indices, 2 - the pictures together, 4 - fewer of them when there is no time; a test turns them by hand (its place is in the log) */
static DWORD g_thread;                  /* the one that draws */
static HGLRC g_context;
static HGLRC(WINAPI *g_context_now)(void);
static PROC(WINAPI *g_proc)(LPCSTR);

/* ------------------------------------------------------------------ 1. the indices on the card */

#define KEPT 0x10000                    /* a power of two */
#define FEW 36                          /* so few go with the call sooner than by a buffer */
#define NO_ADDRESS 0x100000             /* below: a place in a buffer */
typedef struct { const void *volatile at; int count; GLenum type; GLuint buffer; volatile LONG64 mark; unsigned seen; } Kept;
static Kept *g_kept;
static int g_kept_count;
static SIZE_T g_kept_bytes;
static unsigned g_frame = 1;

/* a word for what lies there: of a large one some places all over it, or all of it */
static LONG64 Mark(const BYTE *at, SIZE_T size, int whole)
{
    unsigned __int64 h = size * 0x9E3779B97F4A7C15ULL + 1, v;
    SIZE_T k, step;
    if (whole || size < 256)
    {
        for (k = 0; k + 8 <= size; k += 8)
            memcpy(&v, at + k, 8), h = (h ^ v) * 0x100000001B3ULL, h ^= h >> 29;
        for (; k < size; k++)
            h = (h ^ at[k]) * 0x100000001B3ULL;
        return (LONG64)(h | 1);
    }
    step = size / 8 & ~(SIZE_T)7;
    for (k = 0; k < 8; k++)
        memcpy(&v, at + k * step, 8), h = (h ^ v) * 0x100000001B3ULL, h ^= h >> 29;
    memcpy(&v, at + size - 8, 8);
    h = (h ^ v) * 0x100000001B3ULL;
    return (LONG64)((h ^ h >> 29) | 1);
}

static unsigned Hash(const void *at) { return (unsigned)(((unsigned __int64)at >> 2) * 0x9E3779B97F4A7C15ULL >> 40) & (KEPT - 1); }

/* the buffer with what lies there, for a call that takes them from its beginning; 0 - there is none */
static GLuint OnCard(GLsizei count, GLenum type, const void *at)
{
    SIZE_T size = (SIZE_T)count * (type == GL_UNSIGNED_INT ? 4 : type == GL_UNSIGNED_SHORT ? 2 : 1);
    unsigned k, tries;
    LONG64 mark;
    Kept *e;
    if (count < FEW || (ULONG_PTR)at < NO_ADDRESS || !(g_on & 1))
        return 0;
    for (k = Hash(at), tries = 0; g_kept[k].at && !(g_kept[k].at == at && g_kept[k].count == count && g_kept[k].type == type); k = (k + 1) & (KEPT - 1))
        if (++tries > 200)
            return 0;
    e = &g_kept[k];
    if (!e->at)
    {
        if (g_kept_count > KEPT * 3 / 4)
            return 0;
        pGenBuffers(1, &e->buffer);
        if (!e->buffer)
            return 0;
        e->count = count;
        e->type = type;
        e->at = at;
        e->seen = 0;
        g_kept_count++;
        g_kept_bytes += size;
    }
    if (e->seen != g_frame)
    {
        /* once a frame: is it what lies there still. (Memory that is given back is told below; what the game writes anew at the same place is seen by its mark, and all of it is looked at now and then) */
        mark = ((g_frame ^ k) & 255) == 0 && e->seen ? 0 : Mark((const BYTE *)at, size, 0);
        if (mark == 0 || mark != e->mark)
        {
            /* (a place for buffers the game does not use: none of what it has bound changes) */
            pBindBuffer(GL_COPY_WRITE_BUFFER, e->buffer);
            pBufferData(GL_COPY_WRITE_BUFFER, size, at, GL_STATIC_DRAW);
            InterlockedExchange64(&e->mark, Mark((const BYTE *)at, size, 0));
        }
        e->seen = g_frame;
    }
    return e->buffer;
}

/* one call: n - so many instances, 0 - none; skip - so many corners of the list are left out from its beginning. (The game binds no buffer of indices when it draws from its memory, and none is bound after) */
static void Call(GLenum mode, GLsizei count, GLenum type, const void *at, int n, GLsizei skip)
{
    GLuint buffer = OnCard(count, type, at);
    if (buffer)
    {
        pBindBuffer(GL_ELEMENT_ARRAY_BUFFER, buffer);
        at = NULL;
    }
    count -= skip;
    at = (const BYTE *)at + (SIZE_T)skip * (type == GL_UNSIGNED_INT ? 4 : type == GL_UNSIGNED_SHORT ? 2 : 1);
    if (n)
        pDrawElementsInstanced(mode, count, type, at, n);
    else
        pDrawElements(mode, count, type, at);
    if (buffer)
        pBindBuffer(GL_ELEMENT_ARRAY_BUFFER, 0);
}

/* all of it away: another level, another context, too many */
static void Forget(int delete_them)
{
    int i;
    for (i = 0; i < KEPT && delete_them; i++)
        if (g_kept[i].buffer)
            pDeleteBuffers(1, &g_kept[i].buffer);
    memset(g_kept, 0, KEPT * sizeof(Kept));
    g_kept_count = 0;
    g_kept_bytes = 0;
}

/* the game gives the memory of a mesh back, in whatever thread */
typedef void (*GoneFn)(BYTE *mesh);
static volatile GoneFn g_gone;
static void Gone(BYTE *mesh)
{
    const BYTE *at = PTRAT(mesh, 0x68);
    DWORD size = U32AT(mesh, 0x70);
    unsigned k, tries;
    while (!g_gone)
        Sleep(0);
    if (at && size > 0x14 && g_kept)
        for (k = Hash(at + 0x14), tries = 0; g_kept[k].at && tries < 200; k = (k + 1) & (KEPT - 1), tries++)
            if ((const BYTE *)g_kept[k].at >= at && (const BYTE *)g_kept[k].at < at + size)
                InterlockedExchange64(&g_kept[k].mark, 0);
    g_gone(mesh);
}

/* ------------------------------------------------------------------ 2. the pictures side by side at once */

/* what the shaders of a program are: 1 - it can draw all pictures at once; where its matrices and the number of the picture are, the number it has now */
#define MOST_PROGRAMS 0x10000
typedef struct { BYTE known, fast, water, hair; short number; GLint matrices, picture; } Program;     /* (water: its sheets are drawn by it, eck_deep.c) */
static Program *g_programs;
static Program *g_now;                  /* NULL - none, or one that is not known */
static GLuint g_program;                /* its number for OpenGL */
static int g_program_told;
static int g_can = -1;                  /* whether the driver can: -1 - not asked yet */
static int g_fast_programs;

/* what the game has set for the next call: OpenGL may not know it yet */
static struct
{
    GLint place[4], number;
    GLfloat matrices[32];
    int placed;                         /* it has said a place at all */
    int matrices_wait, matrices_other;  /* those are not sent yet; OpenGL has those of the first picture of the last piece */
} g_next;
static GLint g_places[4][4];            /* the places OpenGL has */
static int g_places_known;              /* 0 - none, 1 - one for all, 4 - each its own */

/* the calls that are gathered: the pictures of one piece */
static struct { GLenum mode, type; GLsizei count, skip; const void *at; int pictures; GLint places[4][4]; GLfloat matrices[4][32]; } g_piece;
static int g_loop;                      /* in one of the game's three functions that draw a piece into all of them in turn */
static int g_grass;                     /* what is drawn now is grass */
static LONG g_count_together, g_count_single;
static int g_checks = 300;              /* so many of the first calls are asked whether they went well */

/* OpenGL as the game thinks it is: before any call that is not one of a piece */
static void Settle(void)
{
    if (g_next.placed && (g_places_known != 1 || memcmp(g_places[0], g_next.place, sizeof g_next.place)))
    {
        pViewport(g_next.place[0], g_next.place[1], g_next.place[2], g_next.place[3]);
        memcpy(g_places[0], g_next.place, sizeof g_next.place);
        g_places_known = 1;
    }
    if (g_now && g_now->fast)
    {
        if (g_next.matrices_wait || g_next.matrices_other)
            pUniformMatrix4fv(g_now->matrices, 2, 0, g_next.matrices);
        if (g_now->picture >= 0 && g_now->number != g_next.number)
            pUniform1i(g_now->picture, g_next.number), g_now->number = (short)g_next.number;
    }
    g_next.matrices_wait = g_next.matrices_other = 0;
}

static BYTE *g_thing;                    /* whose piece is drawn */

/* what has been gathered is drawn: by one call, or - fewer than two - as the game would */
static void Together(void)
{
    int n = g_piece.pictures, i, sides = 0;
    if (!n)
        return;
    g_piece.pictures = 0;
    if (g_now->water)
        DeepBehind(), sides = DeepSides();
    if (g_now->hair)
        DeepHair(g_thing);
    if (g_places_known != 4 || memcmp(g_places, g_piece.places, n * sizeof g_piece.places[0]))
    {
        GLfloat places[16];
        for (i = 0; i < 16; i++)
            places[i] = (GLfloat)((GLint *)g_piece.places)[(i / 4 < n ? i / 4 : 0) * 4 + i % 4];
        pViewportArrayv(0, 4, places);
        memcpy(g_places, g_piece.places, n * sizeof g_piece.places[0]);
        for (i = n; i < 4; i++)
            memcpy(g_places[i], g_piece.places[0], sizeof g_piece.places[0]);
        g_places_known = 4;
    }
    pUniformMatrix4fv(g_now->matrices, n * 2, 0, g_piece.matrices[0]);
    g_next.matrices_other = 1;
    if (g_checks > 0)
        for (i = 0; i < 8 && pGetError(); i++)
            ;
    if (g_now->picture >= 0 && g_now->number)
        pUniform1i(g_now->picture, 0), g_now->number = 0;
    Call(g_piece.mode, g_piece.count, g_piece.type, g_piece.at, n, g_piece.skip);
    if (sides)
        DeepSidesBack();
    g_count_together++;
    if (g_checks > 0)
    {
        GLenum wrong = pGetError();
        g_checks--;
        if (wrong)
        {
            InterlockedAnd(&g_on, ~2);
            Log("fast pictures=one-by-one reason=error-%X", wrong);
        }
    }
}

#define OURS (GetCurrentThreadId() == g_thread)

static void APIENTRY OnDrawElements(GLenum mode, GLsizei count, GLenum type, const void *at)
{
    GLsizei skip = 0;
    int sides = 0;
    if (!OURS)
    {
        pDrawElements(mode, count, type, at);
        return;
    }
    if (g_grass)
    {
        /* (eck_hide.c; whole triangles) */
        float keep = HideGrass(at);
        if (keep < 1)
            skip = count - (GLsizei)(count / 3 * keep) * 3;
        if (skip >= count)
            return;
    }
    if (g_loop && g_now && g_now->fast && g_on & 2)
    {
        /* (a program that does not ask for the number of the picture is not told it) */
        int n = g_piece.pictures;
        if (n && !(g_piece.at == at && g_piece.count == count && g_piece.mode == mode && g_piece.type == type && (g_now->picture < 0 || g_next.number == n) && g_next.matrices_wait))
        {
            Together();
            n = 0;
        }
        if ((g_now->picture < 0 || g_next.number == n) && g_next.matrices_wait && g_next.placed && (n || (*(int *)GAME(PICTURES) > 0 && *(int *)GAME(PICTURES) < 4)))
        {
            if (!n)
                g_piece.at = at, g_piece.count = count, g_piece.skip = skip, g_piece.mode = mode, g_piece.type = type;
            memcpy(g_piece.places[n], g_next.place, sizeof g_next.place);
            memcpy(g_piece.matrices[n], g_next.matrices, sizeof g_next.matrices);
            g_next.matrices_wait = 0;
            g_piece.pictures = n + 1;
            if (n == *(int *)GAME(PICTURES))
                Together();
            return;
        }
    }
    Settle();
    if (g_now && g_now->water)
        DeepBehind(), sides = DeepSides();
    if (g_now && g_now->hair)
        DeepHair(g_thing);
    g_count_single++;
    Call(mode, count, type, at, 0, skip);
    if (sides)
        DeepSidesBack();
}

static void APIENTRY OnDrawArrays(GLenum mode, GLint first, GLsizei count)
{
    if (OURS)
        Together(), Settle();
    pDrawArrays(mode, first, count);
}

static void APIENTRY OnDrawRangeElements(GLenum mode, GLuint first, GLuint last, GLsizei count, GLenum type, const void *at)
{
    if (OURS)
        Together(), Settle();
    pDrawRangeElements(mode, first, last, count, type, at);
}

static void APIENTRY OnMultiDrawArrays(GLenum mode, const GLint *first, const GLsizei *count, GLsizei n)
{
    if (OURS)
        Together(), Settle();
    pMultiDrawArrays(mode, first, count, n);
}

static void APIENTRY OnMultiDrawElements(GLenum mode, const GLsizei *count, GLenum type, const void *const *at, GLsizei n)
{
    if (OURS)
        Together(), Settle();
    pMultiDrawElements(mode, count, type, at, n);
}

static void APIENTRY OnDrawElementsInstanced(GLenum mode, GLsizei count, GLenum type, const void *at, GLsizei n)
{
    if (OURS)
        Together(), Settle();
    pDrawElementsInstanced(mode, count, type, at, n);
}

static void APIENTRY OnViewport(GLint x, GLint y, GLsizei w, GLsizei h)
{
    if (!OURS)
    {
        pViewport(x, y, w, h);
        return;
    }
    g_next.place[0] = x, g_next.place[1] = y, g_next.place[2] = w, g_next.place[3] = h;
    g_next.placed = 1;
}

static void APIENTRY OnGetIntegerv(GLenum what, GLint *to)
{
    if (what == GL_VIEWPORT && OURS && g_next.placed)
        memcpy(to, g_next.place, sizeof g_next.place);
    else
        pGetIntegerv(what, to);
}

static void APIENTRY OnUniformMatrix4fv(GLint at, GLsizei count, GLboolean turned, const GLfloat *what)
{
    if (OURS && g_now && g_now->fast && at == g_now->matrices && count == 2 && !turned)
    {
        memcpy(g_next.matrices, what, sizeof g_next.matrices);
        g_next.matrices_wait = 1;
        return;
    }
    pUniformMatrix4fv(at, count, turned, what);
}

static void APIENTRY OnUniform1i(GLint at, GLint what)
{
    if (OURS && g_now && g_now->fast && at == g_now->picture && at >= 0)
    {
        g_next.number = what;
        return;
    }
    pUniform1i(at, what);
}

static void APIENTRY OnUseProgram(GLuint program)
{
    if (OURS)
    {
        Program *next = program && program < MOST_PROGRAMS && g_programs[program].known ? &g_programs[program] : NULL;
        if (next != g_now || !next)
        {
            Together();
            if (g_now && g_now->fast && (g_next.matrices_wait || (g_now->picture >= 0 && g_now->number != g_next.number)))
                Settle();
            /* (both are a program's own) */
            g_next.number = next ? next->number : 0;
            g_next.matrices_wait = g_next.matrices_other = 0;
        }
        g_now = next;
        g_program = program;
        g_program_told = 1;
    }
    pUseProgram(program);
}

/* ------------------------------------------------------------------ the shaders */

/* the texts of the game's that were changed, for the case that the driver does not take them */
typedef struct { GLuint shader; char *text; } Own;
#define MOST_OWN 4096
static Own g_own[MOST_OWN];

static void OwnText(GLuint shader, const char *text)
{
    Own *o = &g_own[shader % MOST_OWN];
    free(o->text);
    o->text = NULL;
    o->shader = shader;
    if (text && (o->text = (char *)malloc(strlen(text) + 1)) != NULL)
        memcpy(o->text, text, strlen(text) + 1);
}

static const char Extensions[] =
    "#extension GL_ARB_viewport_array : enable\n#extension GL_ARB_shader_viewport_layer_array : enable\n#extension GL_AMD_vertex_shader_viewport_index : enable\n";

/* adds a piece of text; NULL when there is no room */
static char *Put(char *to, const char *end, const char *what, SIZE_T n)
{
    if (!to || to + n + 1 > end)
        return NULL;
    memcpy(to, what, n);
    to[n] = 0;
    return to + n;
}

static int Letter(char c) { return c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' || c >= '0' && c <= '9' || c == '_'; }

/* the game's text of a shader for all pictures at once; NULL - it is not one of those this is for. (free) */
char *FastShader(const char *text, int vertex)
{
    static const char Matrices[] = "uniform mat4 ObjMat[2]", Number[] = "uniform int PassIdx";
    const char *body = text, *p, *declared = strstr(text, Number);
    SIZE_T room = strlen(text) * 2 + 2000;
    char *out, *to, *end;
    if (strstr(text, "gl_InstanceID") || strstr(text, "eckPicture"))
        return NULL;
    if (!strncmp(body, "#version", 8) && (body = strchr(body, '\n')) != NULL)
        body++;
    else
        return NULL;
    if (vertex ? !strstr(text, Matrices) || !strstr(text, "void main()") || strstr(text, "gl_ViewportIndex") : !declared)
        return NULL;
    if ((out = (char *)malloc(room)) == NULL)
        return NULL;
    end = out + room;
    to = Put(out, end, text, body - text);
    if (vertex)
    {
        to = Put(to, end, Extensions, sizeof Extensions - 1);
        to = Put(to, end, "flat out int eckPicture;\n", 25);
        if (!declared)
            to = Put(to, end, "uniform int PassIdx;\n", 21);
    }
    for (p = body; *p && to;)
    {
        int alone = p == text || !Letter(p[-1]);
        if (vertex && alone && !strncmp(p, Matrices, sizeof Matrices - 1))
            to = Put(to, end, "uniform mat4 ObjMat[8]", 22), p += sizeof Matrices - 1;
        else if (alone && !strncmp(p, Number, sizeof Number - 1) && !Letter(p[sizeof Number - 1]))
            to = vertex ? Put(to, end, Number, sizeof Number - 1) : Put(to, end, "flat in int eckPicture", 22), p += sizeof Number - 1;
        else if (vertex && alone && !strncmp(p, "ObjMat[0]", 9))
            to = Put(to, end, "ObjMat[gl_InstanceID * 2]", 25), p += 9;
        else if (vertex && alone && !strncmp(p, "ObjMat[1]", 9))
            to = Put(to, end, "ObjMat[gl_InstanceID * 2 + 1]", 29), p += 9;
        else if (vertex && alone && !strncmp(p, "ObjMat[", 7))
            to = NULL;
        else if (alone && !strncmp(p, "PassIdx", 7) && !Letter(p[7]))
            to = Put(to, end, "eckPicture", 10), p += 7;
        else if (vertex && alone && !strncmp(p, "void main()", 11) && (p = strchr(p, '{')) != NULL)
            to = Put(to, end, "void main() { eckPicture = PassIdx + gl_InstanceID; gl_ViewportIndex = gl_InstanceID;", 85), p++;
        else if (p)
            to = Put(to, end, p, 1), p++;
        else
            to = NULL;
        if (!p)
            break;
    }
    if (!to || !p)
    {
        free(out);
        return NULL;
    }
    return out;
}

/* does the driver let a vertex shader choose the picture */
static int Can(void)
{
    static const char Trial[] = "#version 150\n%suniform mat4 ObjMat[8]; in vec3 vPos; flat out int eckPicture;\n"
                                "void main() { eckPicture = gl_InstanceID; gl_ViewportIndex = gl_InstanceID; gl_Position = ObjMat[gl_InstanceID * 2] * vec4(vPos, 1.0); }\n";
    char text[900], words[300] = "";
    const char *one = text;
    GLuint shader;
    GLint right = 0;
    pViewportArrayv = (void(APIENTRY *)(GLuint, GLsizei, const GLfloat *))g_proc("glViewportArrayv");
    if (!pViewportArrayv)
    {
        Log("fast pictures=one-by-one reason=old-opengl");
        return 0;
    }
    _snprintf_s(text, sizeof text, _TRUNCATE, Trial, Extensions);
    shader = pCreateShader(GL_VERTEX_SHADER);
    pShaderSource(shader, 1, &one, NULL);
    pCompileShader(shader);
    pGetShaderiv(shader, GL_COMPILE_STATUS, &right);
    if (!right)
    {
        pGetShaderInfoLog(shader, sizeof words - 1, NULL, words);
        Log("fast pictures=one-by-one reason=%s", words);
    }
    pDeleteShader(shader);
    return right != 0;
}

static void APIENTRY OnShaderSource(GLuint shader, GLsizei count, const GLchar *const *parts, const GLint *lengths)
{
    char *text = NULL, *ours = NULL, *aired = NULL, *deep = NULL;
    GLint kind = 0;
    SIZE_T size = 0;
    int i;
    if (g_can < 0)
        g_can = Can();
    pGetShaderiv(shader, GL_SHADER_TYPE, &kind);
    if (kind == GL_VERTEX_SHADER || kind == GL_FRAGMENT_SHADER)
    {
        for (i = 0; i < count; i++)
            size += lengths && lengths[i] >= 0 ? (SIZE_T)lengths[i] : strlen(parts[i]);
        if ((text = (char *)malloc(size + 1)) != NULL)
        {
            for (i = 0, size = 0; i < count; i++)
            {
                SIZE_T n = lengths && lengths[i] >= 0 ? (SIZE_T)lengths[i] : strlen(parts[i]);
                memcpy(text + size, parts[i], n);
                size += n;
            }
            text[size] = 0;
            /* (the haze of the open air: eck_air.c; the look into the water: eck_deep.c) */
            aired = kind == GL_FRAGMENT_SHADER ? AirShader(text) : NULL;
            if (kind == GL_FRAGMENT_SHADER && (deep = DeepShader(aired ? aired : text)) != NULL)
            {
                free(aired);
                aired = deep;
            }
            if (kind == GL_FRAGMENT_SHADER && (deep = HairShader(aired ? aired : text)) != NULL)
            {
                free(aired);
                aired = deep;
            }
            ours = g_can ? FastShader(aired ? aired : text, kind == GL_VERTEX_SHADER) : NULL;
            if (!ours && aired)
                ours = aired, aired = NULL;
        }
    }
    OwnText(shader, ours ? text : NULL);
    if (ours)
    {
        const char *one = ours;
        pShaderSource(shader, 1, &one, NULL);
    }
    else
        pShaderSource(shader, count, parts, lengths);
    free(text);
    free(ours);
    free(aired);
}

static void APIENTRY OnLinkProgram(GLuint program)
{
    GLuint shaders[8];
    GLsizei n = 0, i;
    GLint right = 0;
    int vertex = 0, changed = 0;
    pLinkProgram(program);
    if (program >= MOST_PROGRAMS)
        return;
    memset(&g_programs[program], 0, sizeof(Program));
    pGetAttachedShaders(program, 8, &n, shaders);
    for (i = 0; i < n; i++)
    {
        Own *o = &g_own[shaders[i] % MOST_OWN];
        GLint kind = 0;
        if (o->shader != shaders[i] || !o->text)
            continue;
        changed++;
        pGetShaderiv(shaders[i], GL_SHADER_TYPE, &kind);
        vertex |= kind == GL_VERTEX_SHADER;
    }
    if (!changed)
        return;
    pGetProgramiv(program, GL_LINK_STATUS, &right);
    if (!right)
    {
        /* the game's own words again: this program draws its pictures one by one */
        static int said;
        char words[300] = "";
        pGetProgramInfoLog(program, sizeof words - 1, NULL, words);
        for (i = 0; i < n; i++)
        {
            Own *o = &g_own[shaders[i] % MOST_OWN];
            if (o->shader == shaders[i] && o->text)
            {
                const char *one = o->text;
                pShaderSource(shaders[i], 1, &one, NULL);
                pCompileShader(shaders[i]);
            }
        }
        pLinkProgram(program);
        if (said++ < 5)
            Log("fast program=%u pictures=one-by-one reason=%s", program, words);
        return;
    }
    AirLinked(program);
    g_programs[program].water = (BYTE)DeepLinked(program);
    g_programs[program].hair = (BYTE)HairLinked(program);
    g_programs[program].matrices = pGetUniformLocation(program, "ObjMat");
    g_programs[program].picture = pGetUniformLocation(program, "PassIdx");
    g_programs[program].fast = vertex && g_programs[program].matrices >= 0;
    g_programs[program].known = 1;
    if (g_programs[program].fast)
        g_fast_programs++;
}

static void APIENTRY OnDeleteProgram(GLuint program)
{
    if (program && program < MOST_PROGRAMS)
    {
        if (g_now == &g_programs[program])
            g_now = NULL;
        g_programs[program].known = g_programs[program].fast = 0;
    }
    pDeleteProgram(program);
}

/* ------------------------------------------------------------------ the game's three functions */

typedef void (*PieceFn)(BYTE *shading, BYTE *thing, ULONG_PTR piece);
typedef char (*CellsFn)(BYTE *of, BYTE *renderer);
static volatile PieceFn g_piece_fn;
static volatile CellsFn g_grass_fn, g_shade_fn, g_cells_fn;

void FastEnter(void)
{
    g_loop++;
    g_piece.pictures = 0;
}

void FastLeave(void)
{
    Together();
    g_loop--;
}

static void OnePiece(BYTE *shading, BYTE *thing, ULONG_PTR piece)
{
    while (!g_piece_fn)
        Sleep(0);
    FastEnter();
    g_thing = thing;
    g_piece_fn(shading, thing, piece);
    FastLeave();
    g_thing = NULL;
}

/* the same where there is one picture alone (FUN_100200770) */
static void OneAlone(BYTE *shading, BYTE *thing, ULONG_PTR piece)
{
    g_thing = thing;
    ((PieceFn)GAME(0x200770))(shading, thing, piece);
    g_thing = NULL;
}

static char Grass(BYTE *of, BYTE *renderer)
{
    char r;
    while (!g_grass_fn)
        Sleep(0);
    FastEnter();
    g_grass++;
    r = g_grass_fn(of, renderer);
    g_grass--;
    FastLeave();
    return r;
}

/* the grass in a map of shadows */
static char GrassShade(BYTE *of, BYTE *map)
{
    char r;
    while (!g_shade_fn)
        Sleep(0);
    g_grass++;
    r = g_shade_fn(of, map);
    g_grass--;
    return r;
}

static char Cells(BYTE *of, BYTE *renderer)
{
    char r;
    while (!g_cells_fn)
        Sleep(0);
    FastEnter();
    r = g_cells_fn(of, renderer);
    FastLeave();
    return r;
}

/* ------------------------------------------------------------------ */

/* the parts of the module that draw themselves do so by the driver's own functions and put back what they have found: one place for all pictures */
void FastAfter(void) { g_places_known = 0; }

unsigned FastProgram(void)
{
    static void(APIENTRY *ask)(GLenum, GLint *);
    GLint now = 0;
    if (g_program_told)
        return g_program;
    if (!ask)
        ask = (void(APIENTRY *)(GLenum, GLint *))GetProcAddress(GetModuleHandleW(L"opengl32.dll"), "glGetIntegerv");
    if (ask)
        ask(GL_CURRENT_PROGRAM, &now);
    return (unsigned)now;
}

/* ------------------------------------------------------------------ 3. how many pictures there is time for */

#define VIEW 0x4EFC90                   /* +0x1A8 its lens; of a lens: the level of the smoothing */
#define LEVEL 0x1F4
#define HOW_MANY 0x2AEBA0               /* for each level: how many pictures, where their shifts begin: 8 bytes */
#define LEVELS 8
#define ONE_GO 4                        /* so many are drawn side by side */
#define ASKED 4
static void(APIENTRY *pQueryCounter)(GLuint, GLenum);
static void(APIENTRY *pGetQueryObjectui64v)(GLuint, GLenum, unsigned __int64 *);
static void(APIENTRY *pGetQueryObjectuiv)(GLuint, GLenum, GLuint *);
static GLuint g_queries[ASKED][2];
static int g_asked[ASKED], g_ask;
static double g_card;                   /* what the card worked at a picture lately, milliseconds */
static ULONG64 g_cycles;
static double g_cycle;                  /* one of them, milliseconds */
static double g_least = 10;             /* what the screen gives a frame */
static int g_many[LEVELS];              /* the game's own numbers */

static void Clock(void)
{
    LARGE_INTEGER a, b, f;
    ULONG64 x, y;
    DEVMODEW mode;
    memset(&mode, 0, sizeof mode);
    mode.dmSize = sizeof mode;
    if (EnumDisplaySettingsW(NULL, ENUM_CURRENT_SETTINGS, &mode) && mode.dmDisplayFrequency > 1)
        g_least = 1000.0 / min(120, max(60, mode.dmDisplayFrequency));
    QueryPerformanceFrequency(&f);
    QueryPerformanceCounter(&a);
    x = __rdtsc();
    do
        QueryPerformanceCounter(&b);
    while (b.QuadPart - a.QuadPart < f.QuadPart / 500);
    y = __rdtsc();
    g_cycle = (double)(b.QuadPart - a.QuadPart) * 1000 / f.QuadPart / (double)(y - x);
}

static void Many(int level, int n)
{
    int *at = (int *)GAME(HOW_MANY + level * 8);
    DWORD old;
    if (*at == n || !VirtualProtect(at, 4, PAGE_READWRITE, &old))
        return;
    *at = n;
    VirtualProtect(at, 4, old, &old);
}

static void Tell(const char *how, double took)
{
    static int told;
    if (told++ < 30)
        Log("fast smoothing=%s took=%.1f of=%.1f card=%.1f", how, took, g_least, g_card);
}

/* the picture is done: did it fit into its time. (What the thread has worked, without its waiting for the screen; what the card has worked, told some pictures later) */
static void Time(void)
{
    static double mean;
    static int fewer, was, calm, hold = 240, since;
    static double more = 1.6;           /* so many times longer it took with all of them */
    BYTE *view = PTRAT(GAME(VIEW), 0), *lens = view ? PTRAT(view, 0x1A8) : NULL;
    int level = lens ? (int)U32AT(lens, LEVEL) : 0, along = CameraView() != VIEW_GAME, i;
    ULONG64 now = 0;
    double took;
    if (!g_many[0])
        for (i = 0; i < LEVELS; i++)
            g_many[i] = *(int *)GAME(HOW_MANY + i * 8);
    QueryThreadCycleTime(GetCurrentThread(), &now);
    took = (double)(now - g_cycles) * g_cycle;
    if (pQueryCounter && g_queries[0][0])
    {
        if (g_asked[g_ask] == 1)
            pQueryCounter(g_queries[g_ask][1], 0x8E28), g_asked[g_ask] = 2;
        for (i = 0; i < ASKED; i++)
        {
            GLuint there = 0;
            unsigned __int64 from, to;
            if (g_asked[i] != 2)
                continue;
            pGetQueryObjectuiv(g_queries[i][1], 0x8867, &there);
            if (!there)
                continue;
            pGetQueryObjectui64v(g_queries[i][0], 0x8866, &from);
            pGetQueryObjectui64v(g_queries[i][1], 0x8866, &to);
            g_asked[i] = 0;
            g_card = (double)(__int64)(to - from) / 1e6;
        }
    }
    took = max(took, g_card);
    if (level < 0 || level >= LEVELS || g_many[level] <= ONE_GO || !(g_on & 4) || !along || took > 200)
    {
        if (fewer && level >= 0 && level < LEVELS)
            Many(level, g_many[level]);
        fewer = was = 0;
        mean = 0;
        return;
    }
    mean = mean ? mean + (took - mean) * 0.06 : took;
    since++;
    if (!fewer)
    {
        calm = 0;
        if (mean > g_least * 0.96 && since > 45)
        {
            /* (all of them again have not lasted long: the next time it waits longer) */
            hold = was && since < 1200 ? min(hold * 2, 6000) : 240;
            was = 1;
            fewer = 1;
            more = mean;
            since = 0;
            Many(level, ONE_GO);
            Tell("fewer", mean);
        }
    }
    else if (since == 60)
        more = min(2.2, max(1.2, more / mean));
    else if (since > 60)
    {
        calm = mean * more < g_least * 0.85 ? calm + 1 : 0;
        if (calm > hold)
        {
            fewer = 0;
            since = 0;
            Tell("all", mean);
            mean = 0;
            Many(level, g_many[level]);
        }
    }
}

/* and the next begins */
static void Begins(void)
{
    QueryThreadCycleTime(GetCurrentThread(), &g_cycles);
    if (!pQueryCounter || !g_queries[0][0])
        return;
    g_ask = (g_ask + 1) % ASKED;
    if (!g_asked[g_ask])
        pQueryCounter(g_queries[g_ask][0], 0x8E28), g_asked[g_ask] = 1;
}

/* once a frame, in the thread that draws */
static void Frame(void)
{
    static DWORD level;
    static int told;
    HGLRC now;
    g_frame++;
    now = g_context_now();
    g_thread = GetCurrentThreadId();
    if (now != g_context || *(volatile DWORD *)GAME(LOCALE) != level || g_kept_count > KEPT / 2)
    {
        Forget(now == g_context);
        g_context = now;
        level = *(volatile DWORD *)GAME(LOCALE);
        g_places_known = 0;
    }
    if (g_frame % 600 == 0 && told < 20)
    {
        told++;
        Log("fast programs=%d meshes=%d megabytes=%d together=%ld single=%ld a frame", g_fast_programs, g_kept_count, (int)(g_kept_bytes >> 20), g_count_together / 600, g_count_single / 600);
    }
    if (g_frame % 600 == 0)
        g_count_together = g_count_single = 0;
}

static BOOL APIENTRY OnSwapBuffers(HDC dc)
{
    static int asked;
    BOOL done;
    Frame();
    if (!asked)
    {
        asked = 1;
        Clock();
        pQueryCounter = (void(APIENTRY *)(GLuint, GLenum))g_proc("glQueryCounter");
        pGetQueryObjectui64v = (void(APIENTRY *)(GLuint, GLenum, unsigned __int64 *))g_proc("glGetQueryObjectui64v");
        pGetQueryObjectuiv = (void(APIENTRY *)(GLuint, GLenum, GLuint *))g_proc("glGetQueryObjectuiv");
        if (pQueryCounter && pGetQueryObjectui64v && pGetQueryObjectuiv)
            pGenQueries(ASKED * 2, g_queries[0]);
        else
            pQueryCounter = NULL;
    }
    __try
    {
        Time();
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        InterlockedAnd(&g_on, ~4);
    }
    done = pSwapBuffers(dc);
    Begins();
    return done;
}

static DWORD WINAPI Leader(LPVOID param)
{
    HMODULE gl;
    ULONGLONG since = GetTickCount64();
    int there, on;
    (void)param;
    /* the game fills its table when its window is made */
    for (;;)
    {
        there = 1;
#define THERE(type, name, at, args) there &= PTRAT(GAME(at), 0) != NULL;
        TABLE(THERE)
        USED(THERE)
        if (there || GetTickCount64() - since > COMES_UP)
            break;
        Sleep(10);
    }
    if (!there || (gl = GetModuleHandleW(L"opengl32.dll")) == NULL)
    {
        Log("fast off reason=no-functions");
        return 0;
    }
    g_proc = (PROC(WINAPI *)(LPCSTR))GetProcAddress(gl, "wglGetProcAddress");
    g_context_now = (HGLRC(WINAPI *)(void))GetProcAddress(gl, "wglGetCurrentContext");
    g_kept = (Kept *)calloc(KEPT, sizeof(Kept));
    g_programs = (Program *)calloc(MOST_PROGRAMS, sizeof(Program));
    if (!g_proc || !g_context_now || !g_kept || !g_programs)
        return 0;
#define TAKE(type, name, at, args) p##name = (type(APIENTRY *) args)PTRAT(GAME(at), 0);
    TABLE(TAKE)
    USED(TAKE)
    on = (int)g_on;
    if (on & 2)
    {
        g_piece_fn = (PieceFn)Detour(0x1FFBA0, 7, (void *)OnePiece);
        g_grass_fn = (CellsFn)Detour(0x1B42A0, 7, (void *)Grass);
        g_shade_fn = (CellsFn)Detour(0x1B4950, 7, (void *)GrassShade);
        if (!Lead(0x201666, 0x200770, (void *)OneAlone))
            Log("fast one picture alone: another call");
        if (!g_piece_fn || !g_grass_fn || !g_shade_fn)
            InterlockedAnd(&g_on, ~2);
    }
    g_gone = (GoneFn)Detour(0x6B420, 9, (void *)Gone);
#define LEAD(type, name, at, args) InterlockedExchangePointer((void *volatile *)GAME(at), (void *)On##name);
    TABLE(LEAD)
    Log("fast on=%d switch=%p", (int)g_on, (void *)&g_on);
    return 0;
}

/* the ground has one more who leads it away: the views (eck_camera.c, OnGround), they ask for it themselves. After they have looked at the game */
void FastLate(BYTE *image)
{
    if (g_on & 2 && !CameraReady() && PlacesRight(image, Ground, 1, "fast"))
        g_cells_fn = (CellsFn)Detour(0x1B8760, 7, (void *)Cells);
}

void FastStart(BYTE *image, const wchar_t *dir)
{
    wchar_t path[MAX_PATH];
    FILE *f;
    HANDLE t;
    int on = 7;
    _snwprintf_s(path, MAX_PATH, _TRUNCATE, L"%s\\eck_fast.txt", dir);
    if (!_wfopen_s(&f, path, L"rb") && f)
    {
        if (fscanf_s(f, "%d", &on) != 1 || on < 0 || on > 7)
            on = 7;
        fclose(f);
    }
    g_on = on;
    if (!on)
    {
        Log("fast off reason=asked");
        return;
    }
    if (!PlacesRight(image, Places, sizeof Places / sizeof Places[0], "fast"))
        return;
    t = CreateThread(NULL, 0, Leader, NULL, 0, NULL);
    if (t)
        CloseHandle(t);
}
