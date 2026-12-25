/*
 * The country far off (0.9.78, the user's point 78: «Прорисовка хромает в далеке»), in the views from behind and out of the eyes, under an open sky.
 *
 * What was there: the game draws its ground no farther than 54 m before such a view (its pages of pictures reach no farther, eck_ground.c), what stands on it up to 97 m, so houses and towers hung in the air over a gap;
 * past 97 m there was nothing at all. Drawing more by the game's own way costs a call and a dozen of lamps for each of ten thousand things.
 *
 * Here everything that stands still under the sky gets a light copy of itself when the level has begun:
 *  - the ground: a grid of 3 m by the game's own heights, somewhat under them, so that the ground of the game always lies over it; its colours the game bakes itself (FUN_1001aed20, a whole block of 48 m into one page);
 *  - houses, walls, towers, trees, rocks: each mesh is read back from the card once, meshoptimizer (Arseny Kapoulkine, MIT) takes away of it what would not be seen where the copy takes its place - a dot and a half
 *    of the screen -, of the crowns of trees every third card is left, larger; all of them together lie in one buffer, by squares of 48 m;
 *  - their pictures: one of 64 x 64 dots for each material, all in one array.
 * So the whole country is drawn by one call for each of the pictures a frame is made of, after all that is near: only the dots that are seen are reckoned. A thing is drawn by the game while it is near and by its copy from there on, never by both: both go by the same rule (From). That
 * leaves the game less to draw than before.
 *
 * The copies are lit by the sun and by the light of the sky as the kit's editor reckons it (Renderer.Sky.cs), without shadows, and go into the same haze as everything else (eck_air.c). They lie in the depth of the picture: what
 * the game has drawn stands before or behind them as it should, and so does the water it draws afterwards.
 *
 * The work is done in pieces: gathered in one frame, read back some milliseconds a frame, made smaller in a thread of its own, sent to the card in pieces. Till it is there one sees as far as before. What has a body and can be
 * moved has no copy.
 */
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <gl/GL.h>
#include <math.h>
#include <stdlib.h>
#include <string.h>
#include "eck_game.h"
#include "eck_camera.h"
#include "eck_fast.h"
#include "eck_air.h"
#include "eck_open.h"
#include "eck_far.h"

/* of the simplifier (thirdparty/meshoptimizer) */
size_t meshopt_simplify(unsigned int *destination, const unsigned int *indices, size_t index_count, const float *vertex_positions, size_t vertex_count, size_t vertex_positions_stride, size_t target_index_count, float target_error,
                        unsigned int options, float *result_error);
#define ERROR_ABSOLUTE 4
#define PRUNE 8
#define ACROSS_SEAMS 32         /* (its walls are lit by their planes, so nothing is lost where a corner has two pictures or looks two ways) */

#define PICTURES 0x49ACB0       /* how many it draws side by side, less one */
#define PICTURE_AT 0x49ACD0     /* the place of each: x, y, width, height */
#define PICTURE_ALL 0x49AF10    /* what makes a place of the level one of the picture, for each of them */
#define TERRAIN 0x1C30          /* of a scene */
/* of the terrain: how many vertices lie in a row of a block, of how many squares it is less one; its blocks across and behind, by their places */
#define ROW 0x9C
#define LAST_SQUARE 0xAC
#define BLOCKS 0x80
#define ACROSS 0x170
#define BEHIND 0x174
#define BLOCK 4800.0f
/* of a block: its flags (0x80 - it is in the level, 8 - its paint has been read), its vertices */
#define VERTICES 0x38
/* of a scene: its parts; of a part: its things */
#define PARTS_LAST 0x3C4
#define PARTS 0x3C8
#define THINGS_LAST 0x1C8
#define THINGS 0x1D0
/* of a thing */
#define A_MESH 0x2FF1F8         /* the class of what is nothing but a mesh */
#define BALL 0x20
#define WAY 0xA0
#define PARENT 0x128
#define NAME 0x140
#define BODY 0x160
#define THE_LEVEL 0x301ED0      /* the class of the body of a part of the level */
#define PIECES_LAST 0x1C8
#define PIECES 0x1D0
/* of a piece: its streams of corners (FUN_10006a990), the list of its triangles, its material */
#define STREAMS 8
#define LIST 0x98
#define MATERIAL 0xD0

typedef char GLchar;
typedef ptrdiff_t GLsizeiptr, GLintptr;
#define GL_ARRAY_BUFFER 0x8892
#define GL_ELEMENT_ARRAY_BUFFER 0x8893
#define GL_COPY_READ_BUFFER 0x8F36
#define GL_COPY_WRITE_BUFFER 0x8F37
#define GL_TEXTURE_BUFFER 0x8C2A
#define GL_STATIC_DRAW 0x88E4
#define GL_FRAGMENT_SHADER 0x8B30
#define GL_VERTEX_SHADER 0x8B31
#define GL_COMPILE_STATUS 0x8B81
#define GL_LINK_STATUS 0x8B82
#define GL_CURRENT_PROGRAM 0x8B8D
#define GL_VERTEX_ARRAY_BINDING 0x85B5
#define GL_ARRAY_BUFFER_BINDING 0x8894
#define GL_TEXTURE_2D_ARRAY 0x8C1A
#define GL_TEXTURE0 0x84C0
#define GL_ACTIVE_TEXTURE 0x84E0
#define GL_CLAMP_TO_EDGE 0x812F
#define GL_TEXTURE_MAX_LEVEL 0x813D
#define GL_FRAMEBUFFER 0x8D40
#define GL_FRAMEBUFFER_BINDING 0x8CA6
#define GL_COLOR_ATTACHMENT0 0x8CE0
#define GL_FRAMEBUFFER_COMPLETE 0x8CD5
#define GL_FRAMEBUFFER_SRGB 0x8DB9
#define GL_SRGB8 0x8C41
#define GL_SRGB8_ALPHA8 0x8C43
#define GL_RGBA32F 0x8814

#define NEW(F) \
    F(GLuint, CreateShader, (GLenum)) F(void, ShaderSource, (GLuint, GLsizei, const GLchar *const *, const GLint *)) F(void, CompileShader, (GLuint)) F(void, GetShaderiv, (GLuint, GLenum, GLint *)) \
    F(void, GetShaderInfoLog, (GLuint, GLsizei, GLsizei *, GLchar *)) F(GLuint, CreateProgram, (void)) F(void, AttachShader, (GLuint, GLuint)) F(void, LinkProgram, (GLuint)) F(void, GetProgramiv, (GLuint, GLenum, GLint *)) \
    F(void, DeleteShader, (GLuint)) F(void, UseProgram, (GLuint)) F(void, BindAttribLocation, (GLuint, GLuint, const GLchar *)) F(GLint, GetUniformLocation, (GLuint, const GLchar *)) F(void, Uniform1i, (GLint, GLint)) \
    F(void, Uniform1f, (GLint, GLfloat)) F(void, Uniform4f, (GLint, GLfloat, GLfloat, GLfloat, GLfloat)) F(void, UniformMatrix4fv, (GLint, GLsizei, GLboolean, const GLfloat *)) \
    F(void, GenBuffers, (GLsizei, GLuint *)) F(void, DeleteBuffers, (GLsizei, const GLuint *)) F(void, BindBuffer, (GLenum, GLuint)) F(void, BufferData, (GLenum, GLsizeiptr, const void *, GLenum)) \
    F(void, BufferSubData, (GLenum, GLintptr, GLsizeiptr, const void *)) F(void, GetBufferSubData, (GLenum, GLintptr, GLsizeiptr, void *)) F(void, GenVertexArrays, (GLsizei, GLuint *)) F(void, BindVertexArray, (GLuint)) \
    F(void, EnableVertexAttribArray, (GLuint)) F(void, VertexAttribPointer, (GLuint, GLint, GLenum, GLboolean, GLsizei, const void *)) F(void, VertexAttribIPointer, (GLuint, GLint, GLenum, GLsizei, const void *)) \
    F(void, ActiveTexture, (GLenum)) F(void, TexImage3D, (GLenum, GLint, GLint, GLsizei, GLsizei, GLsizei, GLint, GLenum, GLenum, const void *)) F(void, TexBuffer, (GLenum, GLenum, GLuint)) \
    F(void, GenFramebuffers, (GLsizei, GLuint *)) F(void, BindFramebuffer, (GLenum, GLuint)) F(void, FramebufferTextureLayer, (GLenum, GLenum, GLuint, GLint, GLint)) F(GLenum, CheckFramebufferStatus, (GLenum)) \
    F(void, MultiDrawElements, (GLenum, const GLsizei *, GLenum, const void *const *, GLsizei)) F(void, GenerateMipmap, (GLenum)) F(void, BindSampler, (GLuint, GLuint)) \
    F(void, CopyImageSubData, (GLuint, GLenum, GLint, GLint, GLint, GLint, GLuint, GLenum, GLint, GLint, GLint, GLint, GLsizei, GLsizei, GLsizei))
#define OLD(F) \
    F(void, Enable, (GLenum)) F(void, Disable, (GLenum)) F(GLboolean, IsEnabled, (GLenum)) F(void, GetIntegerv, (GLenum, GLint *)) F(void, GetBooleanv, (GLenum, GLboolean *)) F(void, DepthMask, (GLboolean)) \
    F(void, CullFace, (GLenum)) F(void, Viewport, (GLint, GLint, GLsizei, GLsizei)) F(void, DrawArrays, (GLenum, GLint, GLsizei)) F(void, GenTextures, (GLsizei, GLuint *)) F(void, DeleteTextures, (GLsizei, const GLuint *)) \
    F(void, BindTexture, (GLenum, GLuint)) F(void, TexImage2D, (GLenum, GLint, GLint, GLsizei, GLsizei, GLint, GLenum, GLenum, const void *)) F(void, TexParameteri, (GLenum, GLenum, GLint)) F(GLenum, GetError, (void)) \
    F(void, GetTexLevelParameteriv, (GLenum, GLint, GLenum, GLint *)) F(void, ColorMask, (GLboolean, GLboolean, GLboolean, GLboolean)) F(void, DepthFunc, (GLenum))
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

/* ------------------------------------------------------------------ what there is of it */

enum { NOTHING, READS, MAKES, SENDS, THERE, FAILED };
static volatile LONG g_phase;
static volatile LONG g_stop;    /* the level goes: the thread that makes them smaller leaves off */
static HANDLE g_maker;
static DWORD g_level;           /* whose they are (LevelNow) */
static int g_ready;             /* 1 - the game's places are right */
static volatile LONG g_on = 1;  /* (a test turns it by hand: its place is in the log) */
static ULONGLONG g_since, g_shown_since;

#define MOST_THINGS 16000
#define MOST_SOURCES 6000
#define MOST_PIECES 40000
#define MOST_TILES 512
#define TILE 128
#define LEVELS 8
#define LEAST 90.0f             /* smaller things have none, cm */
#define SQUARES 10              /* of 48 m, each way */

/* a mesh of the game's: its corners lie in a buffer of the card, its triangles in the game's memory */
typedef struct { GLuint buffer; DWORD at, uv, up, stride; const BYTE *key; unsigned *list; int count, corners; float *points; float *ups, *uvs; } Source;
typedef struct { int thing, source, tile; BYTE cut, both; float way[12]; } Piece;
typedef struct { const BYTE *thing; } Owner;
static struct { float ball[4]; } *g_things;             /* the middle and the radius of each */
static const BYTE **g_owners;
static int g_thing_count;
static Source *g_sources;
static int g_source_count, g_read;
static Piece *g_pieces;
static int g_piece_count;
/* the materials: the game's own (+0x190 its picture of colour, +0x20 the colour it is multiplied by) */
static struct { const BYTE *material; BYTE cut, black, done; } g_tiles[MOST_TILES];
static int g_tile_count, g_tile_next, g_tiles_done;
/* which thing has a copy: open addressing by its place in memory */
#define TABLE 0x10000
static const BYTE **g_table;

typedef struct { float at[3]; signed char up[4]; WORD uv[2], tile, thing; } Corner;
typedef struct { float lo[3], hi[3]; int first[2][2], count[2][2]; } Square;     /* (how fine: 0 - as it is seen from where the copies begin, 1 - from FINE on; 0 - with one side, 1 - with both) */
#define FINE 13000.0f
static Corner *g_corners;
static unsigned *g_indices;
static int g_corner_count, g_index_count, g_sent[2];
static Square g_squares[SQUARES * SQUARES];

static GLuint g_program, g_ground_program, g_tile_program, g_empty;
static GLint g_all, g_ground_all, g_tl[4];
static GLuint g_array, g_buffers[2], g_ball_buffer, g_ball_texture, g_tile_texture, g_frame;
/* the ground: its corners, squares of 3 m */
#define NODES 129
#define STEP 300.0f
static GLuint g_ground_array, g_ground_buffers[2], g_ground_texture;
static float *g_heights;        /* by whole metres */
#define METRES 385
static int g_block, g_ground_there, g_ground_indices, g_across, g_behind;
#define GROUND_SIDE 256         /* dots of a block's picture */
typedef struct { int size; DWORD colour, lean, gloss, high; } Page;
static Page g_page;
static int g_page_side;
#define PAGE_FRAMES 0x569B40    /* for each size of a page: the number of its frame buffer; +8 how wide it is */

float FarEnd(void) { return g_phase == THERE && g_on ? 30000.0f : 0; }

/* how far from its edge a thing of this size is drawn by the game */
static float From(float radius) { return min(8000.0f, 3000.0f + 12.0f * radius); }
#define FROM_TEXT "min(8000.0, 3000.0 + 12.0 * ball.w)"

static unsigned At(const BYTE *thing) { return (unsigned)(((ULONG_PTR)thing >> 4) * 0x9E3779B97F4A7C15ULL >> 40) & (TABLE - 1); }

int FarHas(const BYTE *thing, float radius, float away)
{
    unsigned k, tries;
    float from = From(radius) + radius;
    if (g_phase != THERE || !g_on || away < from * from)
        return 0;
    for (k = At(thing), tries = 0; g_table[k] && tries < 64; k = (k + 1) & (TABLE - 1), tries++)
        if (g_table[k] == thing)
            return 1;
    return 0;
}

/* ------------------------------------------------------------------ the shaders */

static const char Vertex[] =
    "in vec3 aAt; in vec4 aUp; in vec2 aUv; in uvec2 aOf;\n"
    "uniform mat4 uAll; uniform samplerBuffer uThings;\n"
    "out vec3 vAt, vUp, vUv; flat out float vCut;\n"
    "void main() {\n"
    "    vec4 ball = texelFetch(uThings, int(aOf.y));\n"
    "    vAt = aAt; vUp = aUp.xyz; vUv = vec3(aUv, float(aOf.x & 1023u)); vCut = float(aOf.x >> 15);\n"
    /* (a hair farther off than it is, along the same ray: where the game draws something at the same place it has it) */
    "    gl_Position = distance(ball.xyz, eckEye.xyz) - ball.w < " FROM_TEXT " ? vec4(2.0, 2.0, 2.0, 1.0) : uAll * vec4(eckEye.xyz + (aAt - eckEye.xyz) * 1.002, 1.0);\n"
    "}\n";
static const char Fragment[] =
    "in vec3 vAt, vUp, vUv; flat in float vCut; out vec4 oColor;\n"
    "uniform sampler2DArray uTiles;\n"
    "void main() {\n"
    "    vec4 c = texture(uTiles, vUv);\n"
    "    if (vCut > 0.5 && c.a < 0.45) discard;\n"
    /* (what lies under the sea that has no sheets there any more) */
    "    if (vAt.y < eckSun.w - 4.0 && distance(vAt, eckEye.xyz) > 8800.0) discard;\n"
    /* (a wall by the plane it lies in: what is left of the corners of its stones looks to all sides. A crown is half in its own shade) */
    "    vec3 n = normalize(cross(dFdx(vAt), dFdy(vAt)));\n"
    "    n = dot(n, vAt - eckEye.xyz) > 0.0 ? -n : n;\n"
    "    float falls = vCut > 0.5 ? 0.14 + 0.20 * abs(dot(n, eckSun.xyz)) : max(dot(n, eckSun.xyz), 0.0);\n"
    "    vec3 light = eckLight.rgb * (0.80 * falls) + mix(eckSide.rgb, eckUp.rgb, clamp(n.y, 0.0, 1.0)) * (vCut > 0.5 ? 0.62 : 1.0);\n"
    "    oColor = vec4(eckThrough(c.rgb * light, vAt), 1.0);\n"
    "}\n";
static const char GroundVertex[] =
    "in vec3 aAt; in vec4 aUp; in vec2 aUv;\n"
    "uniform mat4 uAll; out vec3 vAt, vUp; out vec2 vUv;\n"
    "void main() { vAt = aAt; vUp = aUp.xyz; vUv = aUv; gl_Position = uAll * vec4(eckEye.xyz + (aAt - eckEye.xyz) * 1.001, 1.0); }\n";
static const char GroundFragment[] =
    "in vec3 vAt, vUp; in vec2 vUv; out vec4 oColor;\n"
    "uniform sampler2D uGround;\n"
    "void main() {\n"
    "    if (vAt.y < eckSun.w - 4.0 && distance(vAt, eckEye.xyz) > 8800.0) discard;\n"
    "    vec3 n = normalize(vUp), c = texture(uGround, vUv).rgb;\n"
    "    vec3 light = eckLight.rgb * (0.80 * max(dot(n, eckSun.xyz), 0.0)) + mix(eckSide.rgb, eckUp.rgb, clamp(n.y, 0.0, 1.0));\n"
    "    oColor = vec4(eckThrough(c * light, vAt), 1.0);\n"
    "}\n";
/* a picture of the game's made as small as a tile: the mean of a square of its dots */
static const char TileVertex[] = "void main() { gl_Position = vec4(vec2(float((gl_VertexID << 1) & 2), float(gl_VertexID & 2)) * 2.0 - 1.0, 0.0, 1.0); }\n";
static const char TileFragment[] =
    "uniform sampler2D uFrom; uniform vec4 uTint, uHow;\n"         /* uHow: dots of the tile, which smaller copy of the picture, 1 - it is cut out, 1 - there is no picture */
    "out vec4 oColor;\n"
    "void main() {\n"
    "    vec4 c = vec4(0.0);\n"
    "    for (int i = 0; i < 4; i++) c += textureLod(uFrom, (gl_FragCoord.xy + vec2(i & 1, i >> 1) * 0.5 - 0.25) / uHow.x, uHow.y) * 0.25;\n"
    "    if (uHow.w > 0.5) c = vec4(1.0);\n"
    "    oColor = vec4(c.rgb * uTint.rgb, uHow.z > 0.5 ? min(c.a * (1.15 + 0.05 * uHow.y), 1.0) : 1.0);\n"
    "}\n";

static GLuint Program(const char *vertex, const char *fragment, int air)
{
    GLuint program = pCreateProgram(), shader;
    GLint right = 0;
    char words[300] = "";
    int i;
    for (i = 0; i < 2; i++)
    {
        const char *parts[3] = {"#version 150\n", air ? AirText() : "\n", i ? fragment : vertex};
        shader = pCreateShader(i ? GL_FRAGMENT_SHADER : GL_VERTEX_SHADER);
        pShaderSource(shader, 3, parts, NULL);
        pCompileShader(shader);
        pGetShaderiv(shader, GL_COMPILE_STATUS, &right);
        if (!right)
        {
            pGetShaderInfoLog(shader, sizeof words - 1, NULL, words);
            Log("far off shader=%s", words);
            return 0;
        }
        pAttachShader(program, shader);
        pDeleteShader(shader);
    }
    pBindAttribLocation(program, 0, "aAt");
    pBindAttribLocation(program, 1, "aUp");
    pBindAttribLocation(program, 2, "aUv");
    pBindAttribLocation(program, 3, "aOf");
    pLinkProgram(program);
    pGetProgramiv(program, GL_LINK_STATUS, &right);
    if (!right)
    {
        Log("far off program=not-linked");
        return 0;
    }
    if (air)
        AirLinked(program);
    return program;
}

#define UNIT_TILES 22           /* units of pictures the game has no use for */
#define UNIT_THINGS 23

static int Programs(void)
{
    static int tried;
    GLint program = 0;
    if (tried)
        return g_program != 0;
    tried = 1;
    if (!Functions())
    {
        Log("far off reason=old-opengl");
        return 0;
    }
    pGetIntegerv(GL_CURRENT_PROGRAM, &program);
    g_ground_program = Program(GroundVertex, GroundFragment, 1);
    g_tile_program = Program(TileVertex, TileFragment, 0);
    if (!g_ground_program || !g_tile_program || (g_program = Program(Vertex, Fragment, 1)) == 0)
        return 0;
    g_all = pGetUniformLocation(g_program, "uAll");
    g_ground_all = pGetUniformLocation(g_ground_program, "uAll");
    pUseProgram(g_program);
    pUniform1i(pGetUniformLocation(g_program, "uTiles"), UNIT_TILES);
    pUniform1i(pGetUniformLocation(g_program, "uThings"), UNIT_THINGS);
    pUseProgram(g_ground_program);
    pUniform1i(pGetUniformLocation(g_ground_program, "uGround"), UNIT_TILES);
    g_tl[0] = pGetUniformLocation(g_tile_program, "uFrom");
    g_tl[1] = pGetUniformLocation(g_tile_program, "uTint");
    g_tl[2] = pGetUniformLocation(g_tile_program, "uHow");
    pUseProgram((GLuint)program);
    pGenVertexArrays(1, &g_empty);
    pGenFramebuffers(1, &g_frame);
    return 1;
}

/* ------------------------------------------------------------------ gathered: in one frame */

static int TileOf(const BYTE *material)
{
    int i;
    for (i = 0; i < g_tile_count; i++)
        if (g_tiles[i].material == material)
            return i;
    if (g_tile_count == MOST_TILES)
        return 0;
    g_tiles[i].material = material;
    g_tiles[i].cut = (U32AT(material, 0x1CC) & 0x8000) != 0;
    g_tiles[i].black = (U32AT(material, 0x1D0) & 3) == 0;
    g_tiles[i].done = 0;
    return g_tile_count++;
}

/* the triangles of a list of the game's: {a buffer of the card or 0, bytes of a number, how many runs}, then for each run {its kind, how many, they} */
static int ListOf(const BYTE *list, unsigned **to, int *corners)
{
    int size = (int)U32AT(list, 4), runs = (int)U32AT(list, 8), run, i, n = 0, most = 0;
    const BYTE *p = list + 12;
    unsigned *out;
    if (U32AT(list, 0) || (size != 2 && size != 4) || runs < 1 || runs > 64)
        return 0;
    for (run = 0; run < runs; run++)
    {
        int kind = (int)U32AT(p, 0), count = (int)U32AT(p, 4);
        if (count < 0 || count > 3000000 || (kind != GL_TRIANGLES && kind != GL_TRIANGLE_STRIP))
            return 0;
        n += kind == GL_TRIANGLES ? count / 3 * 3 : max(0, count - 2) * 3;
        p += 8 + (SIZE_T)count * size;
    }
    if (n < 3 || (out = *to = (unsigned *)malloc((SIZE_T)n * 4)) == NULL)
        return 0;
    for (run = 0, p = list + 12; run < runs; run++)
    {
        int kind = (int)U32AT(p, 0), count = (int)U32AT(p, 4);
        const BYTE *of = p + 8;
#define NUMBER(k) (size == 2 ? ((const WORD *)of)[k] : ((const DWORD *)of)[k])
        if (kind == GL_TRIANGLES)
            for (i = 0; i < count / 3 * 3; i++)
                *out++ = NUMBER(i);
        else
            for (i = 0; i + 2 < count; i++)
            {
                *out++ = NUMBER(i);
                *out++ = NUMBER(i + 1 + (i & 1));
                *out++ = NUMBER(i + 2 - (i & 1));
            }
        p += 8 + (SIZE_T)count * size;
    }
    for (i = 0; i < n; i++)
        most = max(most, (int)(*to)[i]);
    *corners = most + 1;
    return n;
}

static int SourceOf(const BYTE *piece, const BYTE *list)
{
    static int table[0x4000];
    static const Source *of;
    const BYTE *streams = piece + STREAMS;
    unsigned k = (unsigned)(((ULONG_PTR)list >> 4) * 0x9E3779B97F4A7C15ULL >> 40) & 0x3FFF;
    Source *s;
    if (of != g_sources || !g_source_count)
        memset(table, 0, sizeof table), of = g_sources;
    for (; table[k]; k = (k + 1) & 0x3FFF)
    {
        s = &g_sources[table[k] - 1];
        if (s->key == list && s->buffer == U32AT(streams, 0xC) && s->at == U32AT(streams, 0x18))
            return table[k] - 1;
    }
    if (g_source_count == MOST_SOURCES)
        return -1;
    s = &g_sources[g_source_count];
    memset(s, 0, sizeof *s);
    s->key = list;
    s->buffer = U32AT(streams, 0xC);
    s->at = U32AT(streams, 0x18);
    s->uv = U32AT(streams, 0x20);
    s->up = U32AT(streams, 0x30);
    s->stride = U32AT(streams, 0x50);
    s->count = s->buffer ? ListOf(list, &s->list, &s->corners) : 0;
    table[k] = ++g_source_count;
    return g_source_count - 1;
}

/* does it stand still for good: neither it nor what it hangs on has a body that could move (what the parts of the level themselves have is of another class) */
static int Stands(const BYTE *thing)
{
    int i;
    for (i = 0; thing && i < 16; i++, thing = PTRAT(thing, PARENT))
    {
        const BYTE *body = PTRAT(thing, BODY);
        if (body && *(const ULONG_PTR *)body != (ULONG_PTR)GAME(THE_LEVEL))
            return 0;
    }
    return 1;
}

static void Gather(BYTE *scene)
{
    int parts = (int)U32AT(scene, PARTS_LAST), i, j, k;
    BYTE *list = PTRAT(scene, PARTS);
    for (i = 0; list && i <= parts && i < 4096; i++)
    {
        BYTE *part = PTRAT(list, i * 8), *things = part ? PTRAT(part, THINGS) : NULL;
        int last = part ? (int)U32AT(part, THINGS_LAST) : -1;
        if (!things || !OpenUnderSky(part))
            continue;
        for (j = 0; j <= last && g_thing_count < MOST_THINGS; j++)
        {
            BYTE *thing = PTRAT(things, j * 8), *pieces;
            int n, had = g_piece_count;
            const float *ball;
            if (!thing || *(ULONG_PTR *)thing != (ULONG_PTR)GAME(A_MESH) || (U32AT(thing, 8) & 0x89) != 0x89 || (U32AT(thing, 8) & 0x4000000))
                continue;
            ball = (const float *)(thing + BALL);
            if (!(ball[3] >= LEAST) || !memcmp(thing + NAME, "eck", 3) || !Stands(thing))
                continue;
            pieces = PTRAT(thing, PIECES);
            n = (int)U32AT(thing, PIECES_LAST);
            for (k = 0; pieces && k <= n && k < 64 && g_piece_count < MOST_PIECES; k++)
            {
                BYTE *piece = PTRAT(pieces, k * 8), *material = piece ? PTRAT(piece, MATERIAL) : NULL, *data = piece ? PTRAT(piece, LIST) : NULL, *what = data ? PTRAT(data, 0x68) : NULL;
                Piece *p = &g_pieces[g_piece_count];
                /* (what one sees through has none) */
                if (!material || !what || (U32AT(material, 0x1CC) & 0xF))
                    continue;
                if ((p->source = SourceOf(piece, what)) < 0 || !g_sources[p->source].count)
                    continue;
                p->thing = g_thing_count;
                p->tile = TileOf(material);
                p->cut = g_tiles[p->tile].cut;
                p->both = p->cut || (U32AT(material, 0x1D0) & 0x10) != 0;
                memcpy(p->way, thing + WAY, 12);
                memcpy(p->way + 3, thing + WAY + 16, 12);
                memcpy(p->way + 6, thing + WAY + 32, 12);
                memcpy(p->way + 9, thing + WAY + 48, 12);
                g_piece_count++;
            }
            if (g_piece_count == had)
                continue;
            memcpy(g_things[g_thing_count].ball, ball, 16);
            g_owners[g_thing_count++] = thing;
        }
    }
}

/* ------------------------------------------------------------------ read back from the card, some of it in a frame */

static double Clock(void)
{
    static LARGE_INTEGER second;
    LARGE_INTEGER now;
    if (!second.QuadPart)
        QueryPerformanceFrequency(&second);
    QueryPerformanceCounter(&now);
    return now.QuadPart * 1000.0 / second.QuadPart;
}

static void Stream(const Source *s, DWORD at, int size, float *to)
{
    int i;
    if (!s->stride || s->stride == (DWORD)size * 4)
    {
        pGetBufferSubData(GL_COPY_READ_BUFFER, at, (GLsizeiptr)s->corners * size * 4, to);
        return;
    }
    {
        BYTE *all = (BYTE *)malloc((SIZE_T)s->corners * s->stride);
        if (!all)
            return;
        pGetBufferSubData(GL_COPY_READ_BUFFER, at, (GLsizeiptr)(s->corners - 1) * s->stride + size * 4, all);
        for (i = 0; i < s->corners; i++)
            memcpy(to + i * size, all + (SIZE_T)i * s->stride, size * 4);
        free(all);
    }
}

static int Read(double until)
{
    for (; g_read < g_source_count && Clock() < until; g_read++)
    {
        Source *s = &g_sources[g_read];
        if (!s->count)
            continue;
        s->points = (float *)malloc((SIZE_T)s->corners * 32);
        if (!s->points)
        {
            s->count = 0;
            continue;
        }
        s->ups = s->points + s->corners * 3;
        s->uvs = s->ups + s->corners * 3;
        pBindBuffer(GL_COPY_READ_BUFFER, s->buffer);
        Stream(s, s->at, 3, s->points);
        Stream(s, s->up, 3, s->ups);
        Stream(s, s->uv, 2, s->uvs);
        if (pGetError())
            s->count = 0;       /* (gone meanwhile) */
    }
    pBindBuffer(GL_COPY_READ_BUFFER, 0);
    return g_read == g_source_count;
}

/* ------------------------------------------------------------------ made smaller, in a thread of its own */

static WORD Half(float f)
{
    union { float f; DWORD u; } v;
    int e;
    v.f = f;
    e = (int)(v.u >> 23 & 255) - 112;
    if (e <= 0)
        return (WORD)(v.u >> 16 & 0x8000);
    if (e > 30)
        return (WORD)((v.u >> 16 & 0x8000) | 0x7BFF);
    return (WORD)((v.u >> 16 & 0x8000) | e << 10 | (v.u >> 13 & 0x3FF));
}

static unsigned Root(unsigned *of, unsigned i)
{
    while (of[i] != i)
        i = of[i] = of[of[i]];
    return i;
}

/* Leaves are cards cut out by their pictures: nothing can be taken from a card. One of so many is left, so much larger about its own middle that the crown keeps its leaf. Gives how many numbers are left; the corners
   that move are written over */
static int Leaves(const Source *s, const unsigned *list, int count, unsigned *out, float *points, int of_so_many)
{
    const float larger = of_so_many > 3 ? 2.3f : 1.55f;
    unsigned *of = (unsigned *)malloc((SIZE_T)s->corners * 4), *number = (unsigned *)calloc(s->corners, 4);
    float *middle = (float *)calloc(s->corners, 16);
    int i, k, n = 0, cards = 0;
    if (!of || !number || !middle)
        goto end;
    for (i = 0; i < s->corners; i++)
        of[i] = (unsigned)i;
    for (i = 0; i < count; i += 3)
    {
        unsigned a = Root(of, list[i]);
        of[Root(of, list[i + 1])] = a;
        of[Root(of, list[i + 2])] = a;
    }
    for (i = 0; i < count; i++)
    {
        unsigned r = Root(of, list[i]);
        if (!number[r])
            number[r] = (unsigned)++cards;
        for (k = 0; k < 3; k++)
            middle[r * 4 + k] += s->points[list[i] * 3 + k];
        middle[r * 4 + 3] += 1;
    }
    memcpy(points, s->points, (SIZE_T)s->corners * 12);
    for (i = 0; i < count; i += 3)
    {
        unsigned r = Root(of, list[i]);
        if (cards >= 48 && (number[r] * 2654435761u >> 8) % of_so_many)
            continue;
        for (k = 0; k < 3; k++)
            out[n++] = list[i + k];
    }
    if (cards >= 48)
        for (i = 0; i < s->corners; i++)
        {
            unsigned r = Root(of, (unsigned)i);
            if (middle[r * 4 + 3] > 0)
                for (k = 0; k < 3; k++)
                {
                    float m = middle[r * 4 + k] / middle[r * 4 + 3];
                    points[i * 3 + k] = m + (s->points[i * 3 + k] - m) * larger;
                }
        }
end:
    free(of);
    free(number);
    free(middle);
    return n;
}

typedef struct { int key; unsigned *list; int count; float *points; } Smaller;
#define KINDS 4                 /* of one mesh: it stands there in different sizes */

static DWORD WINAPI Make(void *data)
{
    double began = Clock();
    Smaller *small_ = (Smaller *)calloc((SIZE_T)g_source_count * KINDS * 2, sizeof(Smaller));
    int *which = (int *)malloc((SIZE_T)g_piece_count * 2 * sizeof(int)), *stamp = NULL, *place = NULL;
    int i, k, pass, corners = 0, indices = 0, most = 0, before = 0, after = 0;
    static int counts[SQUARES * SQUARES][2][2];
    int far_;
    (void)data;
    memset(counts, 0, sizeof counts);
    if (!small_ || !which)
        goto failed;
    for (i = 0; i < g_source_count; i++)
        most = max(most, g_sources[i].corners);
    stamp = (int *)calloc(most + 1, sizeof(int));
    place = (int *)malloc((SIZE_T)(most + 1) * sizeof(int));
    if (!stamp || !place)
        goto failed;
    for (far_ = 0; far_ < 2; far_++)
    for (i = 0; i < g_piece_count && !g_stop; i++)
    {
        Piece *p = &g_pieces[i];
        Source *s = &g_sources[p->source];
        Smaller *v = &small_[(p->source * 2 + far_) * KINDS];
        float large = sqrtf(p->way[0] * p->way[0] + p->way[1] * p->way[1] + p->way[2] * p->way[2]), radius = g_things[p->thing].ball[3], wrong = (far_ ? FINE * 1.2f : From(radius)) / 620 / max(large, 0.01f), done = 0;
        int key = 1000 + (int)floorf(logf(wrong) / logf(1.4f)), *mine = &which[far_ * g_piece_count + i];
        *mine = -1;
        if (!s->count)
            continue;
        for (k = 0; k < KINDS && v[k].list && v[k].key != key; k++)
            ;
        if (k == KINDS)
        {
            /* (the finest of those there are) */
            int best = 0;
            for (k = 1; k < KINDS; k++)
                if (abs(v[k].key - key) < abs(v[best].key - key))
                    best = k;
            k = best;
        }
        if (!v[k].list)
        {
            v[k].key = key;
            if ((v[k].list = (unsigned *)malloc((SIZE_T)s->count * 4)) == NULL)
                goto failed;
            before += s->count / 3;
            if (p->cut)
            {
                if ((v[k].points = (float *)malloc((SIZE_T)s->corners * 12)) == NULL)
                    goto failed;
                v[k].count = Leaves(s, s->list, s->count, v[k].list, v[k].points, far_ ? 7 : 3);
            }
            else
            {
                v[k].points = s->points;
                v[k].count = (int)meshopt_simplify(v[k].list, s->list, (size_t)s->count, s->points, (size_t)s->corners, 12, 0, powf(1.4f, (float)(key - 1000)), ERROR_ABSOLUTE | PRUNE | ACROSS_SEAMS, &done);
            }
            after += v[k].count / 3;
        }
        *mine = v[k].count ? (p->source * 2 + far_) * KINDS + k : -1;
    }
    if (g_stop)
        goto failed;
    /* how much of it there is; then all of it, by squares */
    for (pass = 0; pass < 2; pass++)
    {
        int at = 0;
        if (pass)
        {
            g_corners = (Corner *)malloc((SIZE_T)max(1, corners) * sizeof(Corner));
            g_indices = (unsigned *)malloc((SIZE_T)max(1, indices) * 4);
            if (!g_corners || !g_indices)
                goto failed;
            for (i = 0; i < SQUARES * SQUARES; i++)
                for (k = 0; k < 4; k++)
                {
                    g_squares[i].first[k >> 1][k & 1] = at;
                    g_squares[i].count[k >> 1][k & 1] = 0;
                    at += counts[i][k >> 1][k & 1];
                }
            memset(stamp, 0, (SIZE_T)(most + 1) * sizeof(int));
        }
        corners = indices = 0;
        for (i = 0; i < SQUARES * SQUARES; i++)
            for (k = 0; k < 3; k++)
                g_squares[i].lo[k] = 1e9f, g_squares[i].hi[k] = -1e9f;
        for (far_ = 0; far_ < 2; far_++)
        for (i = 0; i < g_piece_count && !g_stop; i++)
        {
            const int mark = far_ * g_piece_count + i + 1;
            const Piece *p = &g_pieces[i];
            const Smaller *v;
            const Source *s = &g_sources[p->source];
            const float *w = p->way, *ball = g_things[p->thing].ball;
            int x, z, square, j, mirrored, *count;
            Square *q;
            if (which[mark - 1] < 0)
                continue;
            v = &small_[which[mark - 1]];
            x = min(SQUARES - 1, max(0, (int)floorf(ball[0] / 4800 + SQUARES * 0.5f)));
            z = min(SQUARES - 1, max(0, (int)floorf(ball[2] / 4800 + SQUARES * 0.5f)));
            square = z * SQUARES + x;
            q = &g_squares[square];
            for (j = 0; j < 3; j++)
            {
                q->lo[j] = min(q->lo[j], ball[j] - ball[3]);
                q->hi[j] = max(q->hi[j], ball[j] + ball[3]);
            }
            if (!pass)
            {
                counts[square][far_][p->both] += v->count;
                indices += v->count;
                for (j = 0; j < v->count; j++)
                    if (stamp[v->list[j]] != mark)
                        stamp[v->list[j]] = mark, corners++;
                continue;
            }
            /* (one that is mirrored looks inwards) */
            mirrored = w[0] * (w[4] * w[8] - w[5] * w[7]) - w[1] * (w[3] * w[8] - w[5] * w[6]) + w[2] * (w[3] * w[7] - w[4] * w[6]) < 0;
            count = &q->count[far_][p->both];
            for (j = 0; j < v->count; j++)
            {
                unsigned c = v->list[mirrored ? j - j % 3 + (3 - j % 3) % 3 : j];
                if (stamp[c] != mark)
                {
                    const float *a = v->points + c * 3, *u = s->ups + c * 3;
                    Corner *to = &g_corners[corners];
                    float up[3], n;
                    int d;
                    for (d = 0; d < 3; d++)
                    {
                        to->at[d] = a[0] * w[d] + a[1] * w[3 + d] + a[2] * w[6 + d] + w[9 + d];
                        up[d] = u[0] * w[d] + u[1] * w[3 + d] + u[2] * w[6 + d];
                    }
                    n = sqrtf(up[0] * up[0] + up[1] * up[1] + up[2] * up[2]);
                    n = n > 1e-6f ? 127 / n : 0;
                    for (d = 0; d < 3; d++)
                        to->up[d] = (signed char)(up[d] * n);
                    to->up[3] = 0;
                    to->uv[0] = Half(s->uvs[c * 2]);
                    to->uv[1] = Half(s->uvs[c * 2 + 1]);
                    to->tile = (WORD)(p->tile | (p->cut ? 0x8000 : 0));
                    to->thing = (WORD)p->thing;
                    stamp[c] = mark;
                    place[c] = corners++;
                }
                g_indices[q->first[far_][p->both] + (*count)++] = (unsigned)place[c];
            }
            indices += v->count;
        }
        if (g_stop)
            goto failed;
    }
    g_corner_count = corners;
    g_index_count = indices;
    {
        int near_ = 0, leaves = 0;
        for (i = 0; i < SQUARES * SQUARES; i++)
            near_ += counts[i][0][0] + counts[i][0][1];
        for (i = 0; i < g_piece_count; i++)
            if (g_pieces[i].cut && which[i] >= 0)
                leaves += small_[which[i]].count;
        Log("far made things=%d meshes=%d triangles=%d of %d, all together %d (leaves %d) and %d, corners %d, in %.0f ms", g_thing_count, g_source_count, after, before, near_ / 3, leaves / 3, (indices - near_) / 3, corners, Clock() - began);
    }
    for (i = 0; i < g_source_count * KINDS * 2; i++)
    {
        if (small_[i].points && small_[i].points != g_sources[i / KINDS / 2].points)
            free(small_[i].points);
        free(small_[i].list);
    }
    free(small_);
    free(which);
    free(stamp);
    free(place);
    InterlockedExchange(&g_phase, SENDS);
    return 0;
failed:
    for (i = 0; small_ && i < g_source_count * KINDS * 2; i++)
    {
        if (small_[i].points && small_[i].points != g_sources[i / KINDS / 2].points)
            free(small_[i].points);
        free(small_[i].list);
    }
    free(small_);
    free(which);
    free(stamp);
    free(place);
    if (!g_stop)
        Log("far off reason=no-memory");
    InterlockedExchange(&g_phase, FAILED);
    return 0;
}

/* ------------------------------------------------------------------ the ground */

/* the heights of all blocks by whole metres, each the lowest within half a metre of it */
static int Heights(BYTE *terrain)
{
    int across = (int)U32AT(terrain, ACROSS), behind = (int)U32AT(terrain, BEHIND), row = (int)U32AT(terrain, ROW), last = (int)U32AT(terrain, LAST_SQUARE), b, r, c, i, j, found = 0;
    BYTE **blocks = (BYTE **)PTRAT(terrain, BLOCKS);
    if (!blocks || across < 1 || behind < 1 || across > 8 || behind > 8 || last != 240 || row < 241 || row > 1000)
        return 0;
    g_across = across;
    g_behind = behind;
    for (i = 0; i < METRES * METRES; i++)
        g_heights[i] = 1e9f;
    for (b = 0; b < across * behind; b++)
    {
        const float *points = blocks[b] ? (const float *)PTRAT(blocks[b], VERTICES) : NULL;
        if (!points)
            continue;
        found++;
        for (r = 0; r <= 48; r++)
            for (c = 0; c <= 48; c++)
            {
                float *to = &g_heights[(b / across * 48 + r) * METRES + b % across * 48 + c], low = *to;
                for (j = max(0, r * 5 - 2); j <= min(240, r * 5 + 2); j++)
                    for (i = max(0, c * 5 - 2); i <= min(240, c * 5 + 2); i++)
                        low = min(low, points[(j * row + i) * 3 + 1]);
                *to = low;
            }
    }
    return found;
}

static float HighAt(int c, int r)
{
    /* the lowest within a metre and a half */
    float low = 1e9f;
    int i, j;
    for (j = max(0, r - 1); j <= min(METRES - 1, r + 1); j++)
        for (i = max(0, c - 1); i <= min(METRES - 1, c + 1); i++)
            low = min(low, g_heights[j * METRES + i]);
    return low;
}

static int GroundMesh(void)
{
    int w = g_across * 16 + 1, h = g_behind * 16 + 1, r, c, i, n = 0;
    float x0 = -g_across * BLOCK / 2, z0 = -g_behind * BLOCK / 2, *high = (float *)malloc((SIZE_T)w * h * 4);
    Corner *corners = (Corner *)calloc((SIZE_T)w * h, sizeof(Corner));
    unsigned *list = (unsigned *)malloc((SIZE_T)(w - 1) * (h - 1) * 24);
    if (!high || !corners || !list)
    {
        free(high);
        free(corners);
        free(list);
        return 0;
    }
    for (r = 0; r < h; r++)
        for (c = 0; c < w; c++)
            high[r * w + c] = HighAt(c * 3, r * 3);
    for (r = 0; r < h; r++)
        for (c = 0; c < w; c++)
        {
            Corner *to = &corners[r * w + c];
            float middle[3], here = high[r * w + c], left = high[r * w + max(0, c - 1)], right = high[r * w + min(w - 1, c + 1)], up = high[max(0, r - 1) * w + c], down = high[min(h - 1, r + 1) * w + c], nx, nz, k;
            here = here > 1e8f ? -100 : here;
            left = left > 1e8f ? here : left, right = right > 1e8f ? here : right, up = up > 1e8f ? here : up, down = down > 1e8f ? here : down;
            nx = (left - right) / (2 * STEP), nz = (up - down) / (2 * STEP);
            k = 127 / sqrtf(1 + nx * nx + nz * nz);
            to->at[0] = x0 + c * STEP;
            to->at[1] = here - 3;
            to->at[2] = z0 + r * STEP;
            to->up[0] = (signed char)(nx * k);
            to->up[1] = (signed char)k;
            to->up[2] = (signed char)(nz * k);
            to->uv[0] = Half((float)c / 128);
            to->uv[1] = Half((float)r / 128);
            /* (a house has a floor of its own, and the land under it may be higher: it stood in the rooms as a lawn) */
            middle[0] = to->at[0] + STEP / 2, middle[1] = here, middle[2] = to->at[2] + STEP / 2;
            if (r + 1 < h && c + 1 < w && OpenHere(middle) && high[r * w + c] < 1e8f && high[r * w + c + 1] < 1e8f && high[(r + 1) * w + c] < 1e8f && high[(r + 1) * w + c + 1] < 1e8f)
            {
                unsigned a = (unsigned)(r * w + c), b = a + 1, d = a + w, e = d + 1;
                unsigned six[6] = {a, d, b, b, d, e};
                for (i = 0; i < 6; i++)
                    list[n++] = six[i];
            }
        }
    pGenBuffers(2, g_ground_buffers);
    pBindBuffer(GL_COPY_WRITE_BUFFER, g_ground_buffers[0]);
    pBufferData(GL_COPY_WRITE_BUFFER, (GLsizeiptr)w * h * sizeof(Corner), corners, GL_STATIC_DRAW);
    pBindBuffer(GL_COPY_WRITE_BUFFER, g_ground_buffers[1]);
    pBufferData(GL_COPY_WRITE_BUFFER, (GLsizeiptr)n * 4, list, GL_STATIC_DRAW);
    g_ground_indices = n;
    free(high);
    free(corners);
    free(list);
    return 1;
}

/* the picture of a block's colours, as the game bakes one for a cell: here for all of its 48 m. The whole is a description of the piece: +8 the page, +0x10 what part of the block it is (0 - all of it), +0x38 which, +0x3C the block */
static int Colours(BYTE *terrain, int b)
{
    BYTE *block = PTRAT(PTRAT(terrain, BLOCKS), b * 8);
    BYTE what[0x50] = {0};
    int smaller;
    if (!block)
        return 1;
    if ((U32AT(block, 0) & 0x88) != 0x88)
        return 0;
    if (!g_page.colour)
    {
        /* (the game has a frame buffer only for pages as large as its own: the smallest of those) */
        int size;
        for (size = 0; size < 7 && !(U32AT(GAME(PAGE_FRAMES), size * 16) && U32AT(GAME(PAGE_FRAMES), size * 16 + 8) >= GROUND_SIDE); size++)
            ;
        if (size == 7)
            return 0;
        g_page_side = (int)U32AT(GAME(PAGE_FRAMES), size * 16 + 8);
        ((void (*)(Page *, int))GAME(0x1AA580))(&g_page, size);
    }
    PTRAT(what, 8) = (BYTE *)&g_page;
    PTRAT(what, 0x3C) = block;
    pDisable(GL_DEPTH_TEST);
    ((void (*)(BYTE *, BYTE *))GAME(0x1AED20))(terrain, what);
    ((void (*)(BYTE *))GAME(0x25040))(PTRAT(GAME(0x49A4A0), 0));
    /* (the game's own baking leaves an error behind every time) */
    for (smaller = 0; smaller < 8 && pGetError(); smaller++)
        ;
    for (smaller = 0; g_page_side >> smaller > GROUND_SIDE; smaller++)
        ;
    if (smaller)
    {
        GLint was = 0;
        pGetIntegerv(GL_TEXTURE_BINDING_2D, &was);
        pBindTexture(GL_TEXTURE_2D, g_page.colour);
        pGenerateMipmap(GL_TEXTURE_2D);
        pBindTexture(GL_TEXTURE_2D, (GLuint)was);
    }
    pCopyImageSubData(g_page.colour, GL_TEXTURE_2D, smaller, 0, 0, 0, g_ground_texture, GL_TEXTURE_2D, 0, b % g_across * GROUND_SIDE, b / g_across * GROUND_SIDE, 0, GROUND_SIDE, GROUND_SIDE, 1);
    return 1;
}

/* ------------------------------------------------------------------ on the card */

static void Layout(GLuint array, const GLuint *buffers, int all)
{
    pBindVertexArray(array);
    pBindBuffer(GL_ARRAY_BUFFER, buffers[0]);
    pBindBuffer(GL_ELEMENT_ARRAY_BUFFER, buffers[1]);
    pEnableVertexAttribArray(0);
    pEnableVertexAttribArray(1);
    pEnableVertexAttribArray(2);
    pVertexAttribPointer(0, 3, GL_FLOAT, 0, sizeof(Corner), (void *)0);
    pVertexAttribPointer(1, 4, GL_BYTE, 1, sizeof(Corner), (void *)12);
    pVertexAttribPointer(2, 2, 0x140B, 0, sizeof(Corner), (void *)16);
    if (all)
    {
        pEnableVertexAttribArray(3);
        pVertexAttribIPointer(3, 2, GL_UNSIGNED_SHORT, sizeof(Corner), (void *)20);
    }
}

static int Send(void)
{
    /* (two megabytes in a frame) */
    const SIZE_T most = 2 << 20;
    SIZE_T sizes[2];
    const BYTE *from[2];
    GLint array = 0, bound = 0;
    int i;
    sizes[0] = (SIZE_T)g_corner_count * sizeof(Corner), sizes[1] = (SIZE_T)g_index_count * 4;
    from[0] = (const BYTE *)g_corners, from[1] = (const BYTE *)g_indices;
    if (!g_buffers[0])
    {
        pGenBuffers(2, g_buffers);
        for (i = 0; i < 2; i++)
        {
            pBindBuffer(GL_COPY_WRITE_BUFFER, g_buffers[i]);
            pBufferData(GL_COPY_WRITE_BUFFER, max(sizes[i], 16), NULL, GL_STATIC_DRAW);
        }
        g_sent[0] = g_sent[1] = 0;
        return 0;
    }
    for (i = 0; i < 2; i++)
        if ((SIZE_T)g_sent[i] < sizes[i])
        {
            SIZE_T n = min(most, sizes[i] - g_sent[i]);
            pBindBuffer(GL_COPY_WRITE_BUFFER, g_buffers[i]);
            pBufferSubData(GL_COPY_WRITE_BUFFER, g_sent[i], n, from[i] + g_sent[i]);
            g_sent[i] += (int)n;
            return 0;
        }
    pGenBuffers(1, &g_ball_buffer);
    pBindBuffer(GL_TEXTURE_BUFFER, g_ball_buffer);
    pBufferData(GL_TEXTURE_BUFFER, (GLsizeiptr)max(1, g_thing_count) * 16, g_things, GL_STATIC_DRAW);
    pBindBuffer(GL_TEXTURE_BUFFER, 0);
    pGetIntegerv(GL_VERTEX_ARRAY_BINDING, &array);
    pGetIntegerv(GL_ARRAY_BUFFER_BINDING, &bound);
    if (!g_array)
        pGenVertexArrays(1, &g_array);
    Layout(g_array, g_buffers, 1);
    pBindVertexArray((GLuint)array);
    pBindBuffer(GL_ARRAY_BUFFER, (GLuint)bound);
    free(g_corners);
    free(g_indices);
    g_corners = NULL;
    g_indices = NULL;
    return 1;
}

/* the pictures of some materials more: those the game has read by now */
static void Tiles(int most)
{
    GLint program = 0, array = 0, frame = 0, place[4], active = 0, was = 0;
    GLboolean blend = pIsEnabled(GL_BLEND), depth = pIsEnabled(GL_DEPTH_TEST), cull = pIsEnabled(GL_CULL_FACE), cut = pIsEnabled(GL_SCISSOR_TEST), srgb = pIsEnabled(GL_FRAMEBUFFER_SRGB);
    int tries, level;
    if (g_tiles_done == g_tile_count)
        return;
    pGetIntegerv(GL_CURRENT_PROGRAM, &program);
    pGetIntegerv(GL_VERTEX_ARRAY_BINDING, &array);
    pGetIntegerv(GL_FRAMEBUFFER_BINDING, &frame);
    pGetIntegerv(GL_VIEWPORT, place);
    pGetIntegerv(GL_ACTIVE_TEXTURE, &active);
    pActiveTexture(GL_TEXTURE0 + UNIT_TILES);
    pGetIntegerv(GL_TEXTURE_BINDING_2D, &was);
    pBindSampler(UNIT_TILES, 0);
    pDisable(GL_BLEND);
    pDisable(GL_DEPTH_TEST);
    pDisable(GL_CULL_FACE);
    pDisable(GL_SCISSOR_TEST);
    pEnable(GL_FRAMEBUFFER_SRGB);
    pUseProgram(g_tile_program);
    pBindVertexArray(g_empty);
    pBindFramebuffer(GL_FRAMEBUFFER, g_frame);
    pUniform1i(g_tl[0], UNIT_TILES);
    for (tries = 0; tries < 24 && most > 0; tries++)
    {
        int k = g_tile_next++ % g_tile_count;
        const BYTE *material = g_tiles[k].material, *picture;
        GLint w = 0, h = 0, smaller;
        if (g_tiles[k].done)
            continue;
        picture = PTRAT(material, 0x190);
        if (picture && !g_tiles[k].black && (!U32AT(picture, 0x58) || (U32AT(picture, 0x5C) & 0xF)))
            continue;
        if (picture && !g_tiles[k].black)
        {
            pBindTexture(GL_TEXTURE_2D, U32AT(picture, 0x58));
            pGetTexLevelParameteriv(GL_TEXTURE_2D, 0, GL_TEXTURE_WIDTH, &w);
            pGetTexLevelParameteriv(GL_TEXTURE_2D, 0, GL_TEXTURE_HEIGHT, &h);
            if (w < 2 && h < 2)
                continue;
        }
        for (smaller = 0; (max(w, h) >> smaller) > TILE; smaller++)
            ;
        for (level = 0; level < LEVELS; level++)
        {
            pFramebufferTextureLayer(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, g_tile_texture, level, k);
            pViewport(0, 0, TILE >> level, TILE >> level);
            if (g_tiles[k].black)
                pUniform4f(g_tl[1], 0, 0, 0, 1);
            else
                pUniform4f(g_tl[1], F32AT(material, 0x20), F32AT(material, 0x24), F32AT(material, 0x28), 1);
            pUniform4f(g_tl[2], (float)(TILE >> level), (float)(smaller + level), g_tiles[k].cut, picture && !g_tiles[k].black ? 0.0f : 1.0f);
            pDrawArrays(GL_TRIANGLES, 0, 3);
        }
        g_tiles[k].done = 1;
        g_tiles_done++;
        most--;
    }
    pBindTexture(GL_TEXTURE_2D, (GLuint)was);
    pActiveTexture(active);
    pBindFramebuffer(GL_FRAMEBUFFER, (GLuint)frame);
    pBindVertexArray((GLuint)array);
    pUseProgram((GLuint)program);
    pViewport(place[0], place[1], place[2], place[3]);
    FastAfter();
    (blend ? pEnable : pDisable)(GL_BLEND);
    (depth ? pEnable : pDisable)(GL_DEPTH_TEST);
    (cull ? pEnable : pDisable)(GL_CULL_FACE);
    (cut ? pEnable : pDisable)(GL_SCISSOR_TEST);
    (srgb ? pEnable : pDisable)(GL_FRAMEBUFFER_SRGB);
}

static void TilesBegin(void)
{
    GLint active = 0, was = 0;
    BYTE *plain = (BYTE *)malloc((SIZE_T)TILE * TILE * 4 * g_tile_count);
    int level;
    if (!plain)
        return;
    /* (till a picture has been read: stone in general) */
    for (level = 0; level < TILE * TILE * g_tile_count; level++)
        plain[level * 4] = 96, plain[level * 4 + 1] = 90, plain[level * 4 + 2] = 80, plain[level * 4 + 3] = 255;
    pGetIntegerv(GL_ACTIVE_TEXTURE, &active);
    pActiveTexture(GL_TEXTURE0 + UNIT_TILES);
    pGetIntegerv(0x8C1D, &was);
    if (!g_tile_texture)
        pGenTextures(1, &g_tile_texture);
    pBindTexture(GL_TEXTURE_2D_ARRAY, g_tile_texture);
    for (level = 0; level < LEVELS; level++)
        pTexImage3D(GL_TEXTURE_2D_ARRAY, level, GL_SRGB8_ALPHA8, TILE >> level, TILE >> level, g_tile_count, 0, GL_RGBA, GL_UNSIGNED_BYTE, plain);
    pTexParameteri(GL_TEXTURE_2D_ARRAY, GL_TEXTURE_MAX_LEVEL, LEVELS - 1);
    pTexParameteri(GL_TEXTURE_2D_ARRAY, GL_TEXTURE_MIN_FILTER, GL_LINEAR_MIPMAP_LINEAR);
    pTexParameteri(GL_TEXTURE_2D_ARRAY, GL_TEXTURE_MAG_FILTER, GL_LINEAR);
    pTexParameteri(GL_TEXTURE_2D_ARRAY, GL_TEXTURE_WRAP_S, GL_REPEAT);
    pTexParameteri(GL_TEXTURE_2D_ARRAY, GL_TEXTURE_WRAP_T, GL_REPEAT);
    pBindTexture(GL_TEXTURE_2D_ARRAY, (GLuint)was);
    pActiveTexture(active);
    free(plain);
    g_tile_next = g_tiles_done = 0;
}

static void GroundTexture(void)
{
    GLint was = 0;
    pGetIntegerv(GL_TEXTURE_BINDING_2D, &was);
    if (!g_ground_texture)
        pGenTextures(1, &g_ground_texture);
    pBindTexture(GL_TEXTURE_2D, g_ground_texture);
    pTexImage2D(GL_TEXTURE_2D, 0, GL_SRGB8, GROUND_SIDE * 8, GROUND_SIDE * 8, 0, GL_RGB, GL_UNSIGNED_BYTE, NULL);
    pTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, GL_LINEAR);
    pTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, GL_LINEAR);
    pTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_S, GL_CLAMP_TO_EDGE);
    pTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_T, GL_CLAMP_TO_EDGE);
    pBindTexture(GL_TEXTURE_2D, (GLuint)was);
}

/* ------------------------------------------------------------------ a level comes and goes */

static void Forget(void)
{
    int i;
    if (g_maker)
    {
        InterlockedExchange(&g_stop, 1);
        WaitForSingleObject(g_maker, INFINITE);
        CloseHandle(g_maker);
        g_maker = NULL;
        InterlockedExchange(&g_stop, 0);
    }
    for (i = 0; i < g_source_count; i++)
        free(g_sources[i].list), free(g_sources[i].points);
    free(g_corners), free(g_indices);
    g_corners = NULL, g_indices = NULL;
    if (g_buffers[0])
        pDeleteBuffers(2, g_buffers), g_buffers[0] = g_buffers[1] = 0;
    if (g_ball_buffer)
        pDeleteBuffers(1, &g_ball_buffer), g_ball_buffer = 0;
    if (g_ground_buffers[0])
        pDeleteBuffers(2, g_ground_buffers), g_ground_buffers[0] = g_ground_buffers[1] = 0;
    g_source_count = g_piece_count = g_thing_count = g_tile_count = g_read = g_tiles_done = 0;
    g_block = g_ground_there = g_ground_indices = 0;
    if (g_table)
        memset((void *)g_table, 0, TABLE * sizeof *g_table);
    InterlockedExchange(&g_phase, NOTHING);
}

static int Room(void)
{
    if (!g_table)
    {
        g_table = (const BYTE **)calloc(TABLE, sizeof *g_table);
        g_things = calloc(MOST_THINGS, sizeof *g_things);
        g_owners = (const BYTE **)calloc(MOST_THINGS, sizeof *g_owners);
        g_sources = (Source *)calloc(MOST_SOURCES, sizeof *g_sources);
        g_pieces = (Piece *)calloc(MOST_PIECES, sizeof *g_pieces);
        g_heights = (float *)malloc((SIZE_T)METRES * METRES * 4);
    }
    return g_table && g_things && g_owners && g_sources && g_pieces && g_heights;
}

static void Step(BYTE *scene, BYTE *terrain)
{
    double now = Clock();
    int i;
    switch (g_phase)
    {
    case NOTHING:
    {
        static int waited;
        int n = (int)U32AT(terrain, ACROSS) * (int)U32AT(terrain, BEHIND), there = 0;
        BYTE **blocks = (BYTE **)PTRAT(terrain, BLOCKS);
        if (n < 1 || n > 64 || !blocks || !Programs() || !Room())
        {
            InterlockedExchange(&g_phase, FAILED);
            return;
        }
        /* (the ground comes block by block, the things of the level with it) */
        for (i = 0; i < n; i++)
            if (blocks[i])
            {
                if (!(U32AT(blocks[i], 0) & 0x80))
                    return;
                there++;
            }
        if (!there)
            return;
        for (i = 0; i < 8 && pGetError(); i++)
            ;
        Gather(scene);
        if (g_thing_count < 1 && waited++ < 300)
            return;
        waited = 0;
        if (!Heights(terrain) || g_thing_count < 1)
        {
            Log("far off reason=nothing-there things=%d parts=%d", g_thing_count, (int)U32AT(scene, PARTS_LAST));
            InterlockedExchange(&g_phase, FAILED);
            return;
        }
        g_ground_there = GroundMesh();
        GroundTexture();
        TilesBegin();
        Log("far gathers things=%d pieces=%d meshes=%d materials=%d in %.1f ms", g_thing_count, g_piece_count, g_source_count, g_tile_count, Clock() - now);
        g_since = GetTickCount64();
        InterlockedExchange(&g_phase, READS);
        return;
    }
    case READS:
        if (Read(now + 2.5))
        {
            InterlockedExchange(&g_phase, MAKES);
            g_maker = CreateThread(NULL, 0, Make, NULL, 0, NULL);
            if (g_maker)
                SetThreadPriority(g_maker, THREAD_PRIORITY_BELOW_NORMAL);
            else
                InterlockedExchange(&g_phase, FAILED);
        }
        break;
    case SENDS:
        if (g_block < g_across * g_behind || !Send())
            break;
        for (i = 0; i < g_thing_count; i++)
        {
            unsigned k = At(g_owners[i]);
            while (g_table[k])
                k = (k + 1) & (TABLE - 1);
            g_table[k] = g_owners[i];
        }
        {
            GLint array = 0, bound = 0, was = 0;
            pGetIntegerv(GL_VERTEX_ARRAY_BINDING, &array);
            pGetIntegerv(GL_ARRAY_BUFFER_BINDING, &bound);
            pGetIntegerv(GL_TEXTURE_BINDING_2D, &was);
            if (!g_ground_array)
                pGenVertexArrays(1, &g_ground_array);
            Layout(g_ground_array, g_ground_buffers, 0);
            pBindVertexArray((GLuint)array);
            pBindBuffer(GL_ARRAY_BUFFER, (GLuint)bound);
            pBindTexture(GL_TEXTURE_2D, g_ground_texture);
            pGenerateMipmap(GL_TEXTURE_2D);
            pTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, GL_LINEAR_MIPMAP_LINEAR);
            pBindTexture(GL_TEXTURE_2D, (GLuint)was);
        }
        for (i = 0; i < g_source_count; i++)
            free(g_sources[i].list), free(g_sources[i].points), g_sources[i].list = NULL, g_sources[i].points = NULL;
        g_shown_since = GetTickCount64();
        i = (int)pGetError();
        Log("far there after %d ms error=%X turn=%p", (int)(g_shown_since - g_since), i, (void *)&g_on);
        InterlockedExchange(&g_phase, i ? FAILED : THERE);
        break;
    }
    if (g_phase != FAILED)
    {
        if (g_block < g_across * g_behind && Colours(terrain, g_block))
            g_block++;
        Tiles(g_phase == THERE ? 1 : 4);
    }
}

static char Frame(void *data)
{
    __try
    {
        BYTE *player = PTRAT(GAME(PLAYER), 0), *scene = player ? SceneOf(player) : NULL, *terrain = scene ? PTRAT(scene, TERRAIN) : NULL, *env = scene ? PTRAT(scene, 0x1C08) : NULL;
        int in = scene && *(volatile DWORD *)GAME(IN_LEVEL);
        DWORD level = in ? LevelNow(scene) : 0;
        if (level != g_level)
        {
            if (g_phase != NOTHING)
                Forget();
            g_level = level;
        }
        /* (from the first moment one of our views is looked through) */
        if (level && terrain && env && env[0x329] && OpenCountry() && (g_phase != NOTHING || CameraView() != VIEW_GAME) && g_phase != FAILED)
            Step(scene, terrain);
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("far off reason=fault phase=%ld", g_phase);
        InterlockedExchange(&g_phase, FAILED);
    }
    ((QueueFn)GAME(0x1A890))(GAME(MAIN_QUEUE), Frame, data);
    return 0;
}

/* ------------------------------------------------------------------ drawn */

/* is a box within the picture (m - what makes a place of the level one of it) */
static int Seen(const float *m, const float *lo, const float *hi)
{
    int out[5] = {0}, i, k;
    for (i = 0; i < 8; i++)
    {
        float x = i & 1 ? hi[0] : lo[0], y = i & 2 ? hi[1] : lo[1], z = i & 4 ? hi[2] : lo[2], c[4];
        for (k = 0; k < 4; k++)
            c[k] = m[k] * x + m[4 + k] * y + m[8 + k] * z + m[12 + k];
        out[0] += c[0] < -c[3], out[1] += c[0] > c[3], out[2] += c[1] < -c[3], out[3] += c[1] > c[3], out[4] += c[3] < 0;
    }
    for (k = 0; k < 5; k++)
        if (out[k] == 8)
            return 0;
    return 1;
}

void FarDraw(BYTE *camera)
{
    static const GLenum Switches[] = {GL_DEPTH_TEST, GL_BLEND, GL_CULL_FACE, GL_SCISSOR_TEST};
    static GLsizei counts[2][SQUARES * SQUARES];
    static const void *firsts[2][SQUARES * SQUARES];
    GLboolean had[4], depth = 1;
    GLint program = 0, array = 0, place[4] = {0}, active = 0;
    int i, k, n = *(int *)GAME(PICTURES), many[2] = {0};
    const float *all = (const float *)GAME(PICTURE_ALL);
    (void)camera;
    if (g_phase != THERE || !g_on || !AirNow()->on)
        return;
    for (i = 0; i < SQUARES * SQUARES; i++)
    {
        const Square *q = &g_squares[i];
        const float *eye = AirNow()->eye;
        float x = max(0, max(q->lo[0] - eye[0], eye[0] - q->hi[0])), z = max(0, max(q->lo[2] - eye[2], eye[2] - q->hi[2])), away = x * x + z * z;
        int far_ = away > FINE * FINE;
        if (away > FarEnd() * FarEnd() || !Seen(all, q->lo, q->hi))
            continue;
        for (k = 0; k < 2; k++)
            if (q->count[far_][k])
            {
                counts[k][many[k]] = q->count[far_][k];
                firsts[k][many[k]++] = (const void *)((SIZE_T)q->first[far_][k] * 4);
            }
    }
    for (i = 0; i < 4; i++)
        had[i] = pIsEnabled(Switches[i]);
    pGetBooleanv(GL_DEPTH_WRITEMASK, &depth);
    pGetIntegerv(GL_CURRENT_PROGRAM, &program);
    pGetIntegerv(GL_VERTEX_ARRAY_BINDING, &array);
    pGetIntegerv(GL_VIEWPORT, place);
    pGetIntegerv(GL_ACTIVE_TEXTURE, &active);
    pEnable(GL_DEPTH_TEST);
    pDisable(GL_BLEND);
    pDisable(GL_SCISSOR_TEST);
    pDepthMask(1);
    pActiveTexture(GL_TEXTURE0 + UNIT_THINGS);
    if (!g_ball_texture)
        pGenTextures(1, &g_ball_texture);
    pBindTexture(GL_TEXTURE_BUFFER, g_ball_texture);
    pTexBuffer(GL_TEXTURE_BUFFER, GL_RGBA32F, g_ball_buffer);
    pActiveTexture(GL_TEXTURE0 + UNIT_TILES);
    pBindSampler(UNIT_TILES, 0);
    pBindSampler(UNIT_THINGS, 0);
    pBindTexture(GL_TEXTURE_2D_ARRAY, g_tile_texture);
    pUseProgram(g_program);
    pBindVertexArray(g_array);
    for (k = 0; k < 2; k++)
    {
        (k ? pDisable : pEnable)(GL_CULL_FACE);
        for (i = 0; i <= n && i < 4 && many[k]; i++)
        {
            const int *at = (const int *)GAME(PICTURE_AT) + i * 4;
            pViewport(at[0], at[1], at[2], at[3]);
            pUniformMatrix4fv(g_all, 1, 0, all + i * 16);
            pMultiDrawElements(GL_TRIANGLES, counts[k], GL_UNSIGNED_INT, firsts[k], many[k]);
        }
    }
    if (g_ground_there)
    {
        pBindTexture(GL_TEXTURE_2D, g_ground_texture);
        pUseProgram(g_ground_program);
        pBindVertexArray(g_ground_array);
        for (i = 0; i <= n && i < 4; i++)
        {
            const int *at = (const int *)GAME(PICTURE_AT) + i * 4;
            GLsizei count = g_ground_indices;
            const void *first = NULL;
            pViewport(at[0], at[1], at[2], at[3]);
            pUniformMatrix4fv(g_ground_all, 1, 0, all + i * 16);
            pMultiDrawElements(GL_TRIANGLES, &count, GL_UNSIGNED_INT, &first, 1);
        }
        pBindTexture(GL_TEXTURE_2D, 0);
    }
    pBindTexture(GL_TEXTURE_2D_ARRAY, 0);
    pActiveTexture(active);
    pBindVertexArray((GLuint)array);
    pUseProgram((GLuint)program);
    pViewport(place[0], place[1], place[2], place[3]);
    FastAfter();
    pDepthMask(depth);
    for (i = 0; i < 4; i++)
        (had[i] ? pEnable : pDisable)(Switches[i]);
}

static const Site Places[] = {
    {"TerrainUpdate", 0x1B7F50, 24, "53 57 56 41 54 41 55 41 56 41 57 48 8D 64 24 E0 49 89 CE 48 89 D3 41 B7"},
    {"TerrainPage", 0x1AA580, 24, "53 56 48 8D 64 24 B8 48 89 CB 48 63 C2 8B 35 AD D7 11 00 89 C1 D3 E6 89"},
    {"PageBaked", 0x1AED20, 24, "53 57 56 41 54 41 55 41 56 41 57 48 8D A4 24 D0 FE FF FF 66 0F 7F B4 24"},
    {"MainFrame", 0x25040, 24, "53 56 48 8D 64 24 D8 48 89 CB 8B 53 08 B9 40 8D 00 00 FF 15 38 40 47 00"},
};

void FarStart(BYTE *image)
{
    if (!CameraReady() || !QueuesReady() || !PlacesRight(image, Places, sizeof Places / sizeof Places[0], "far"))
        return;
    g_ready = 1;
    ((QueueFn)GAME(0x1A890))(GAME(MAIN_QUEUE), Frame, NULL);
}
