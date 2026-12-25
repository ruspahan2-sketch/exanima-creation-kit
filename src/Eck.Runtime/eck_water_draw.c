/*
 * How the water looks (0.9.72, the user's point 58).
 *
 * The game has no water; the kit lays sheets of its own over the pools and seas of a level (GroundWater.cs) — furniture with the game's standard surface and three pictures all sheets share: colour and
 * how much it hides, the lean of the waves, the gloss. A picture covers 48 x 48 m and there are 2 x 2 sets of them, a sheet knows its place there, so at any moment every place within 48 m of the middle of
 * the view has texels of its own; farther off they repeat. Once a frame, before the game draws, those that are seen are painted anew here — what is far less often — by the words the view of the editor
 * draws its water with too (Water.glsl, it comes in eck_water.bin); the game then lights them as anything else: its lamps, its sun, its shadows.
 *
 * Ripples: a small sheet of numbers of its own round the camera, 25.6 x 25.6 m, that waves run over; whatever moves in the water (eck_water.c tells) pushes it.
 *
 * All is done in the thread that draws, between two frames, and every switch of OpenGL that is touched is put back: the game remembers what it has set and does not ask.
 */
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <gl/GL.h>
#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include "eck_water_draw.h"
#include "eck_fast.h"
#include "eck_deep.h"

#define TEXTURES 0x49B710       /* the library of pictures: +0x18 the last of the list, +0x20 the list by names */
#define LIBRARY_LOCK 0x49B7A0
#define TEXTURE_DETAIL 0x2AC040
#define BOUND 0x49B600          /* which picture the game has bound to every unit: 16 bytes each */
#define VIEW 0x4EFC90           /* +0x19C, +0x1A0 its size, +0x1A8 the lens (+0xB4 — how much it brings near), +0x1C0 the camera (+0x40 its axes, +0x64 its place) */

/* what the GL of windows.h does not have */
typedef char GLchar;
#define GL_TEXTURE0 0x84C0
#define GL_ACTIVE_TEXTURE 0x84E0
#define GL_CLAMP_TO_EDGE 0x812F
#define GL_TEXTURE_MAX_LEVEL 0x813D
#define GL_FRAMEBUFFER 0x8D40
#define GL_DRAW_FRAMEBUFFER 0x8CA9
#define GL_READ_FRAMEBUFFER 0x8CA8
#define GL_DRAW_FRAMEBUFFER_BINDING 0x8CA6
#define GL_READ_FRAMEBUFFER_BINDING 0x8CAA
#define GL_COLOR_ATTACHMENT0 0x8CE0
#define GL_FRAMEBUFFER_COMPLETE 0x8CD5
#define GL_FRAGMENT_SHADER 0x8B30
#define GL_VERTEX_SHADER 0x8B31
#define GL_COMPILE_STATUS 0x8B81
#define GL_LINK_STATUS 0x8B82
#define GL_CURRENT_PROGRAM 0x8B8D
#define GL_VERTEX_ARRAY_BINDING 0x85B5
#define GL_FRAMEBUFFER_SRGB 0x8DB9
#define GL_SAMPLER_BINDING 0x8919
#define GL_RGBA16F 0x881A
#define GL_RG16F 0x822F
#define GL_RG8 0x822B
#define GL_RG 0x8227
#define GL_SRGB8_ALPHA8 0x8C43
#define GL_PIXEL_UNPACK_BUFFER 0x88EC
#define GL_PIXEL_UNPACK_BUFFER_BINDING 0x88EF

#define FUNCTIONS(F) \
    F(void, ActiveTexture, (GLenum)) F(GLuint, CreateShader, (GLenum)) F(void, ShaderSource, (GLuint, GLsizei, const GLchar *const *, const GLint *)) F(void, CompileShader, (GLuint)) \
    F(void, GetShaderiv, (GLuint, GLenum, GLint *)) F(void, GetShaderInfoLog, (GLuint, GLsizei, GLsizei *, GLchar *)) F(GLuint, CreateProgram, (void)) F(void, AttachShader, (GLuint, GLuint)) \
    F(void, BindFragDataLocation, (GLuint, GLuint, const GLchar *)) F(void, LinkProgram, (GLuint)) F(void, GetProgramiv, (GLuint, GLenum, GLint *)) F(void, UseProgram, (GLuint)) \
    F(void, GetProgramInfoLog, (GLuint, GLsizei, GLsizei *, GLchar *)) F(GLint, GetUniformLocation, (GLuint, const GLchar *)) F(void, Uniform1i, (GLint, GLint)) F(void, Uniform1f, (GLint, GLfloat)) \
    F(void, Uniform3f, (GLint, GLfloat, GLfloat, GLfloat)) F(void, Uniform4f, (GLint, GLfloat, GLfloat, GLfloat, GLfloat)) F(void, Uniform4fv, (GLint, GLsizei, const GLfloat *)) \
    F(void, GenVertexArrays, (GLsizei, GLuint *)) F(void, BindVertexArray, (GLuint)) F(void, GenFramebuffers, (GLsizei, GLuint *)) F(void, BindFramebuffer, (GLenum, GLuint)) \
    F(void, FramebufferTexture2D, (GLenum, GLenum, GLenum, GLuint, GLint)) F(GLenum, CheckFramebufferStatus, (GLenum)) F(void, DrawBuffers, (GLsizei, const GLenum *)) \
    F(void, BindBuffer, (GLenum, GLuint)) F(void, DeleteShader, (GLuint)) F(void, Uniform2f, (GLint, GLfloat, GLfloat)) F(void, GenerateMipmap, (GLenum))

#define DECLARE(type, name, args) static type(APIENTRY *gl##name) args;
FUNCTIONS(DECLARE)
static void(APIENTRY *glBindSampler)(GLuint, GLuint);       /* (3.3: a driver may lack it, then the game does not use it either) */

/* the functions of 1.1, out of the library the game has loaded itself: the module is not bound to it */
#define OLD(F) \
    F(void, BindTexture, (GLenum, GLuint)) F(void, TexImage2D, (GLenum, GLint, GLint, GLsizei, GLsizei, GLint, GLenum, GLenum, const void *)) F(void, TexParameteri, (GLenum, GLenum, GLint)) \
    F(void, GenTextures, (GLsizei, GLuint *)) F(void, DeleteTextures, (GLsizei, const GLuint *)) F(void, Enable, (GLenum)) F(void, Disable, (GLenum)) F(GLboolean, IsEnabled, (GLenum)) F(void, GetIntegerv, (GLenum, GLint *)) \
    F(void, GetBooleanv, (GLenum, GLboolean *)) F(void, Viewport, (GLint, GLint, GLsizei, GLsizei)) F(void, Scissor, (GLint, GLint, GLsizei, GLsizei)) F(void, DrawArrays, (GLenum, GLint, GLsizei)) \
    F(GLenum, GetError, (void)) F(void, ColorMask, (GLboolean, GLboolean, GLboolean, GLboolean)) F(void, PixelStorei, (GLenum, GLint)) F(const GLubyte *, GetString, (GLenum)) \
    F(void, ClearColor, (GLfloat, GLfloat, GLfloat, GLfloat)) F(void, Clear, (GLbitfield)) F(void, GetFloatv, (GLenum, GLfloat *)) F(void, TexParameterf, (GLenum, GLenum, GLfloat))
#define DECLARE_OLD(type, name, args) static type(APIENTRY *p##name) args;
OLD(DECLARE_OLD)

static int Functions(void)
{
    HMODULE gl = GetModuleHandleW(L"opengl32.dll");
    PROC(WINAPI *of)(LPCSTR);
    HGLRC(WINAPI *now)(void);
    if (!gl || (of = (PROC(WINAPI *)(LPCSTR))GetProcAddress(gl, "wglGetProcAddress")) == NULL || (now = (HGLRC(WINAPI *)(void))GetProcAddress(gl, "wglGetCurrentContext")) == NULL || !now())
        return 0;
#define TAKE(type, name, args) \
    if ((gl##name = (type(APIENTRY *) args)of("gl" #name)) == NULL) \
        return 0;
#define TAKE_OLD(type, name, args) \
    if ((p##name = (type(APIENTRY *) args)GetProcAddress(gl, "gl" #name)) == NULL) \
        return 0;
    FUNCTIONS(TAKE)
    OLD(TAKE_OLD)
    glBindSampler = (void(APIENTRY *)(GLuint, GLuint))of("glBindSampler");
    return 1;
}

/* ------------------------------------------------------------------ the programs */

static const char Vertex[] = "#version 150\nvoid main() { gl_Position = vec4(vec2(float((gl_VertexID << 1) & 2), float(gl_VertexID & 2)) * 2.0 - 1.0, 0.0, 1.0); }\n";

static const char Before[] =
    "#version 150\n"
    "uniform sampler2D uWtrMap, uWtrRip, uWtrSmall, uWtrSwell; uniform vec4 uWtrAt; uniform vec3 uWtrRipAt; uniform float uWtrTime, uWtrLight; uniform vec4 uWtrEye;\n"
    "uniform vec4 uWindow;\n"           /* the middle of the cell (X, Z), what a picture covers, how many texels it has */
    "uniform vec3 uSet;\n"              /* where the picture begins (X, Z), after how much all of them repeat */
    "uniform float uRaw;\n"             /* 1 - the shader of the sheets lays the colour itself (eck_deep.c): it is told of the foam, the light on the bottom, the depth */
    "out vec4 oColour, oLean, oGloss;\n"
    /* a dot of the screen seen aslant is long: the card takes eight texels along it (Smaller), what is longer still it blurs. From above a dot is smaller than a texel */
    "float wtrFoot(vec2 at) { float away = length(vec3(at.x - uWtrEye.x, uWtrEye.y, at.y - uWtrEye.z)); return away * 0.0014 * max(1.0, away / max(uWtrEye.y, 20.0) / 8.0); }\n"
    "#define WTR_FOOT(at) (uWtrEye.w > 0.0 ? wtrFoot(at) : 0.0)\n";

/* the picture's columns go along X, its rows against Z; which of the places a texel stands for: the one nearest to the middle of the cell that is painted */
static const char After[] =
    "void main()\n"
    "{\n"
    "    vec2 at = vec2(gl_FragCoord.x, -gl_FragCoord.y) / uWindow.w * uWindow.z + uSet.xy;\n"
    "    at += uSet.z * floor((uWindow.xy - at) / uSet.z + 0.5);\n"
    "    Water w = wtrAt(at);\n"
    "    vec3 n = normalize(vec3(-w.slope.x, w.slope.y, 1.0));\n"
    "    oColour = vec4(w.colour, w.covers);\n"
    "    oLean = vec4(n * 0.5 + 0.5, 1.0);\n"
    "    oGloss = vec4(w.gloss);\n"
    "#ifdef WTR_RAW\n"
    "    if (uRaw > 0.5) { oColour = vec4(w.foam, w.play, w.damp, w.there); oGloss = vec4(sqrt(min(w.deep / 400.0, 1.0)), w.wild, 0.0, 1.0); }\n"
    "#endif\n"
    "}\n";

/* the pictures of the small waves */
static const char BeforeWaves[] = "#version 150\nuniform vec4 uWave[72]; uniform float uWaveSize; out vec4 oWaves;\n";
static const char AfterWaves[] = "void main() { oWaves = wtrWaves(gl_FragCoord.xy); }\n";

/* waves of the ripples: r — the height now, g — a step ago, b — foam. What moves in the water leaves a hill where it was and a hollow where it is; at the shore a wave turns back */
static const char Ripples[] =
    "#version 150\n"
    "uniform sampler2D uWas, uWtrMap; uniform vec4 uWtrAt, uWindow, uWindowWas; uniform int uCount; uniform vec4 uFrom[32], uTo[32];\n"
    "out vec4 oNow;\n"
    "vec4 was(ivec2 t, vec2 at)\n"
    "{\n"
    "    vec2 off = abs(at - uWindowWas.xy);\n"
    "    if (max(off.x, off.y) >= uWindowWas.z * 0.5) return vec4(0.0);\n"
    "    int n = int(uWindow.w);\n"
    "    return texelFetch(uWas, ivec2((t.x + n) % n, (t.y + n) % n), 0);\n"
    "}\n"
    "float deep(vec2 at) { return texture(uWtrMap, (at - uWtrAt.xy) * uWtrAt.zw).r; }\n"
    "void main()\n"
    "{\n"
    "    ivec2 t = ivec2(gl_FragCoord.xy);\n"
    "    float one = uWindow.z / uWindow.w;\n"
    "    vec2 at = gl_FragCoord.xy * one;\n"
    "    at += uWindow.z * floor((uWindow.xy - at) / uWindow.z + 0.5);\n"
    "    if (deep(at) < 0.0) { oNow = vec4(0.0); return; }\n"
    "    vec4 s = was(t, at);\n"
    "    vec2 e = vec2(one, 0.0);\n"
    "    vec4 l = was(t - ivec2(1, 0), at - e.xy), r = was(t + ivec2(1, 0), at + e.xy), u = was(t - ivec2(0, 1), at - e.yx), d = was(t + ivec2(0, 1), at + e.yx);\n"
    "    float hl = deep(at - e.xy) < 0.0 ? s.r : l.r, hr = deep(at + e.xy) < 0.0 ? s.r : r.r, hu = deep(at - e.yx) < 0.0 ? s.r : u.r, hd = deep(at + e.yx) < 0.0 ? s.r : d.r;\n"
    "    float h = 2.0 * s.r - s.g + 0.21 * (hl + hr + hu + hd - 4.0 * s.r);\n"
    "    h = mix(h, (hl + hr + hu + hd) * 0.25, 0.012) * 0.996;\n"
    "    float foam = mix(s.b, (l.b + r.b + u.b + d.b) * 0.25, 0.10) * 0.988;\n"
    "    for (int i = 0; i < uCount; i++)\n"
    "    {\n"
    "        vec2 a = at - uFrom[i].xy, b = at - uTo[i].xy;\n"
    "        float k = 1.0 / max(uTo[i].z * uTo[i].z, 1.0), left = exp(-dot(a, a) * k), here = exp(-dot(b, b) * k);\n"
    "        h += left * uFrom[i].w - here * uTo[i].w;\n"
    "        foam = max(foam, here * uFrom[i].z);\n"
    "    }\n"
    "    oNow = vec4(clamp(h, -14.0, 14.0), clamp(s.r, -14.0, 14.0), foam, 1.0);\n"
    "}\n";

static GLuint Program(const char *const *parts, int count, const char *what, const char *const *outs, int out_count)
{
    GLuint program = glCreateProgram(), shader;
    GLint ok = 0;
    char words[400] = "";
    const char *vertex = Vertex;
    int i;
    for (i = 0; i < 2; i++)
    {
        shader = glCreateShader(i ? GL_FRAGMENT_SHADER : GL_VERTEX_SHADER);
        if (i)
            glShaderSource(shader, count, parts, NULL);
        else
            glShaderSource(shader, 1, &vertex, NULL);
        glCompileShader(shader);
        glGetShaderiv(shader, GL_COMPILE_STATUS, &ok);
        if (!ok)
        {
            glGetShaderInfoLog(shader, sizeof words - 1, NULL, words);
            Log("water off shader=%s: %s", what, words);
            return 0;
        }
        glAttachShader(program, shader);
        glDeleteShader(shader);
    }
    for (i = 0; i < out_count; i++)
        glBindFragDataLocation(program, i, outs[i]);
    glLinkProgram(program);
    glGetProgramiv(program, GL_LINK_STATUS, &ok);
    if (!ok)
    {
        glGetProgramInfoLog(program, sizeof words - 1, NULL, words);
        Log("water off program=%s: %s", what, words);
        return 0;
    }
    return program;
}

/* ------------------------------------------------------------------ what there is of it */

#define COVERS 4800.0f          /* cm: what a picture covers (GroundWater.Covers) */
#define CELLS 8                 /* cells of the level each way */
#define SETS 2                  /* sets of pictures each way (GroundWater.Sets) */
#define ALL (COVERS * SETS)
#define MOST_CELLS 1024
#define RIPPLE_SIDE 512
#define RIPPLE_COVERS 2560.0f
#define RIPPLE_STEP 8           /* milliseconds */

static int g_ready;             /* 1 — the programs are there, -1 — something has failed: the sheets stay as they lie in the package */
static GLuint g_paint, g_step, g_empty, g_frames[SETS * SETS], g_frame_ripples[2], g_ripples[2], g_map;
static GLint g_at[12], g_st[8];
#define WAVES_SIDE 256          /* WaterWaves.Side */
static GLuint g_waves, g_frame_waves[2], g_wave_pictures[2];
static GLint g_wv[2];
static int g_side, g_now;
static float g_ripple_at[2];
static int g_ripple_alive;      /* so many milliseconds till the last ripple has gone */
static const char *const PictureNames[3] = {"eckwtc", "eckwtn", "eckwtg"};
static BYTE *g_pictures[SETS * SETS][3];
static GLuint g_ours[SETS * SETS][3];               /* the numbers for OpenGL we have given them */
static int g_need, g_found;     /* the sets the level needs, bits; those that are there and ours: the game reads one when a sheet with it comes near */
static int g_can_raw, g_raw;    /* the pictures can tell of what the water is instead of its colour; they do */
static int g_low, g_plain;      /* 1 — the view goes far over the water: what is far takes smaller copies of the pictures; the sets that have none, bits */
static int g_slots[SETS * SETS][CELLS * CELLS];    /* which cell of the level each part of a picture shows, + 1 */

/* the cell of the pictures a cell of the level lies in: the set, the column and the row in it */
static int SlotOf(const WaterLevel *level, int c, int r, int *column, int *row)
{
    int x = (int)floorf((level->x + c * 600) / 600 + 0.5f) % (CELLS * SETS), z = (int)floorf((level->z + r * 600) / 600 + 0.5f) % (CELLS * SETS);
    x += x < 0 ? CELLS * SETS : 0;
    z += z < 0 ? CELLS * SETS : 0;
    *column = x % CELLS;
    *row = z % CELLS;
    return x / CELLS + z / CELLS * SETS;
}

static int Make(const WaterLook *look)
{
    static const char *const outs[] = {"oColour", "oLean", "oGloss"}, *const one[] = {"oNow"}, *const waves[] = {"oWaves"};
    static const GLenum three[] = {GL_COLOR_ATTACHMENT0, GL_COLOR_ATTACHMENT0 + 1, GL_COLOR_ATTACHMENT0 + 2};
    static const char *const names[] = {"uWtrMap", "uWtrRip", "uWtrAt", "uWtrRipAt", "uWtrTime", "uWindow", "uSet", "uWtrLight", "uWtrEye", "uWtrSmall", "uWtrSwell", "uRaw"},
                      *const step_names[] = {"uWas", "uWtrMap", "uWtrAt", "uWindow", "uWindowWas", "uCount", "uFrom", "uTo"};
    const char *paint[4], *step = Ripples;
    int i;
    paint[0] = Before;
    paint[1] = look->look;
    /* (words of an older kit do not know of it) */
    g_can_raw = strstr(look->look, "w.there = there;") != NULL;
    paint[2] = g_can_raw ? "\n#define WTR_RAW\n" : "\n";
    paint[3] = After;
    if ((g_paint = Program(paint, 4, "paint", outs, 3)) == 0 || (g_step = Program(&step, 1, "ripples", one, 1)) == 0)
        return 0;
    paint[0] = BeforeWaves;
    paint[1] = look->waves;
    paint[2] = AfterWaves;
    if ((g_waves = Program(paint, 3, "waves", waves, 1)) == 0)
        return 0;
    g_wv[0] = glGetUniformLocation(g_waves, "uWave");
    g_wv[1] = glGetUniformLocation(g_waves, "uWaveSize");
    for (i = 0; i < 12; i++)
        g_at[i] = glGetUniformLocation(g_paint, names[i]);
    for (i = 0; i < 8; i++)
        g_st[i] = glGetUniformLocation(g_step, step_names[i]);
    glGenVertexArrays(1, &g_empty);
    glGenFramebuffers(SETS * SETS, g_frames);
    glGenFramebuffers(2, g_frame_ripples);
    glGenFramebuffers(2, g_frame_waves);
    pGenTextures(2, g_wave_pictures);
    for (i = 0; i < 2; i++)
    {
        pBindTexture(GL_TEXTURE_2D, g_wave_pictures[i]);
        pTexImage2D(GL_TEXTURE_2D, 0, GL_RGBA16F, WAVES_SIDE, WAVES_SIDE, 0, GL_RGBA, GL_FLOAT, NULL);
        pTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, GL_LINEAR_MIPMAP_LINEAR);
        pTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, GL_LINEAR);
        pTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_S, GL_REPEAT);
        pTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_T, GL_REPEAT);
        glGenerateMipmap(GL_TEXTURE_2D);
        glBindFramebuffer(GL_FRAMEBUFFER, g_frame_waves[i]);
        glFramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, g_wave_pictures[i], 0);
        if (glCheckFramebufferStatus(GL_FRAMEBUFFER) != GL_FRAMEBUFFER_COMPLETE)
            return 0;
    }
    pGenTextures(2, g_ripples);
    pGenTextures(1, &g_map);
    for (i = 0; i < 2; i++)
    {
        pBindTexture(GL_TEXTURE_2D, g_ripples[i]);
        pTexImage2D(GL_TEXTURE_2D, 0, GL_RGBA16F, RIPPLE_SIDE, RIPPLE_SIDE, 0, GL_RGBA, GL_FLOAT, NULL);
        pTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, GL_LINEAR);
        pTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, GL_LINEAR);
        pTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAX_LEVEL, 0);
        glBindFramebuffer(GL_FRAMEBUFFER, g_frame_ripples[i]);
        glFramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, GL_TEXTURE_2D, g_ripples[i], 0);
        if (glCheckFramebufferStatus(GL_FRAMEBUFFER) != GL_FRAMEBUFFER_COMPLETE)
            return 0;
        pClear(GL_COLOR_BUFFER_BIT);
    }
    for (i = 0; i < SETS * SETS; i++)
    {
        glBindFramebuffer(GL_FRAMEBUFFER, g_frames[i]);
        glDrawBuffers(3, three);
    }
    g_side = *(int *)GAME(TEXTURE_DETAIL) >= 2 ? 2048 : 1024;
    return 1;
}

/* The pictures of the sheets in the game's library, when they have been read: from then on they are ours to paint. The room the game has made for them cannot be made over (glTexStorage2D), so they get
   another number for OpenGL; with the level the game lets that go as its own */
static int Pictures(const WaterLevel *level)
{
    static unsigned asked;
    BYTE *library = PTRAT(GAME(TEXTURES), 0), *lock = PTRAT(GAME(LIBRARY_LOCK), 0), **list;
    int i, k, n, set;
    if (!g_need)
        for (i = 0; i < level->columns * level->rows; i++)
            if (level->cells[i].samples)
                g_need |= 1 << SlotOf(level, i % level->columns, i / level->columns, &k, &n);
    /* (one the game has read anew meanwhile is its own again) */
    for (set = 0; set < SETS * SETS; set++)
        for (k = 0; k < 3 && g_found >> set & 1; k++)
            if (U32AT(g_pictures[set][k], 0x58) != g_ours[set][k])
                g_found &= ~(1 << set);
    if (g_found == g_need || (asked++ % 12 && g_found) || !library || !lock)
        return g_found != 0;
    ((void (*)(BYTE *))GAME(0x1A410))(lock);
    for (set = 0; set < SETS * SETS; set++)
        if (!(g_found >> set & 1))
            memset(g_pictures[set], 0, sizeof g_pictures[set]);
    n = *(int *)(library + 0x18);
    list = (BYTE **)PTRAT(library, 0x20);
    for (i = 0; list && i <= n; i++)
        for (k = 0; k < 3; k++)
            /* (+0x58 its number for OpenGL; +0x5C: it is still being read or waits for its turn) */
            if (list[i] && !_strnicmp((const char *)list[i] + 8, PictureNames[k], strlen(PictureNames[k])) && U32AT(list[i], 0x58) && !(U32AT(list[i], 0x5C) & 0xF))
            {
                set = ((const char *)list[i])[8 + strlen(PictureNames[k])] - '0';
                if (set >= 0 && set < SETS * SETS && g_need >> set & 1 && !(g_found >> set & 1))
                    g_pictures[set][k] = list[i];
            }
    ((void (*)(BYTE *))GAME(0x1A430))(lock);
    for (set = 0; set < SETS * SETS; set++)
    {
        if (g_found >> set & 1 || !g_pictures[set][0] || !g_pictures[set][1] || !g_pictures[set][2])
            continue;
        glBindFramebuffer(GL_FRAMEBUFFER, g_frames[set]);
        for (k = 0; k < 3; k++)
        {
            GLuint picture, was = U32AT(g_pictures[set][k], 0x58);
            pGenTextures(1, &picture);
            U32AT(g_pictures[set][k], 0x58) = g_ours[set][k] = picture;
            /* (the game does not bind anew what it has bound) */
            for (i = 0; i < 32; i++)
                if (PTRAT(GAME(BOUND), i * 16) == g_pictures[set][k])
                    PTRAT(GAME(BOUND), i * 16) = NULL;
            pDeleteTextures(1, &was);
            pBindTexture(GL_TEXTURE_2D, picture);
            if (k == 0)
                pTexImage2D(GL_TEXTURE_2D, 0, GL_SRGB8_ALPHA8, g_side, g_side, 0, GL_RGBA, GL_UNSIGNED_BYTE, NULL);
            else if (k == 1)
                pTexImage2D(GL_TEXTURE_2D, 0, GL_RG16F, g_side, g_side, 0, GL_RG, GL_FLOAT, NULL);
            else
                pTexImage2D(GL_TEXTURE_2D, 0, GL_RG8, g_side, g_side, 0, GL_RG, GL_UNSIGNED_BYTE, NULL);
            pTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAX_LEVEL, 0);
            pTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, GL_LINEAR);
            pTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, GL_LINEAR);
            /* (beside its last texel lies the first one of the next picture, not its own first one: a line would be seen there) */
            pTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_S, GL_CLAMP_TO_EDGE);
            pTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_T, GL_CLAMP_TO_EDGE);
            glFramebufferTexture2D(GL_FRAMEBUFFER, GL_COLOR_ATTACHMENT0 + k, GL_TEXTURE_2D, picture, 0);
        }
        if (glCheckFramebufferStatus(GL_FRAMEBUFFER) != GL_FRAMEBUFFER_COMPLETE)
        {
            Log("water off frame=%X", glCheckFramebufferStatus(GL_FRAMEBUFFER));
            g_ready = -1;
            return 0;
        }
        pClear(GL_COLOR_BUFFER_BIT);
        g_found |= 1 << set;
        g_plain |= 1 << set;
        memset(g_slots[set], 0, sizeof g_slots[set]);
        Log("water pictures set=%d of %X side=%d", set, g_need, g_side);
    }
    return g_found != 0;
}

/* ------------------------------------------------------------------ the switches of OpenGL, as they were */

typedef struct
{
#define UNITS 4                 /* the units of pictures that are used here */
    GLint program, vertices, draw, read, view[4], scissor[4], active, unpack, textures[UNITS], samplers[UNITS], align;
    GLboolean blend, depth, cull, cut, srgb, stencil, mask[4];
    GLfloat clear[4];
} Switches;

static void Keep(Switches *s)
{
    int i;
    pGetIntegerv(GL_CURRENT_PROGRAM, &s->program);
    pGetIntegerv(GL_VERTEX_ARRAY_BINDING, &s->vertices);
    pGetIntegerv(GL_DRAW_FRAMEBUFFER_BINDING, &s->draw);
    pGetIntegerv(GL_READ_FRAMEBUFFER_BINDING, &s->read);
    pGetIntegerv(GL_VIEWPORT, s->view);
    pGetIntegerv(GL_SCISSOR_BOX, s->scissor);
    pGetIntegerv(GL_ACTIVE_TEXTURE, &s->active);
    pGetIntegerv(GL_PIXEL_UNPACK_BUFFER_BINDING, &s->unpack);
    pGetIntegerv(GL_UNPACK_ALIGNMENT, &s->align);
    pGetFloatv(GL_COLOR_CLEAR_VALUE, s->clear);
    for (i = 0; i < UNITS; i++)
    {
        glActiveTexture(GL_TEXTURE0 + i);
        pGetIntegerv(GL_TEXTURE_BINDING_2D, &s->textures[i]);
        s->samplers[i] = 0;
        if (glBindSampler)
        {
            pGetIntegerv(GL_SAMPLER_BINDING, &s->samplers[i]);
            glBindSampler(i, 0);
        }
    }
    s->blend = pIsEnabled(GL_BLEND);
    s->depth = pIsEnabled(GL_DEPTH_TEST);
    s->cull = pIsEnabled(GL_CULL_FACE);
    s->cut = pIsEnabled(GL_SCISSOR_TEST);
    s->srgb = pIsEnabled(GL_FRAMEBUFFER_SRGB);
    s->stencil = pIsEnabled(GL_STENCIL_TEST);
    pGetBooleanv(GL_COLOR_WRITEMASK, s->mask);
    pDisable(GL_BLEND);
    pDisable(GL_DEPTH_TEST);
    pDisable(GL_CULL_FACE);
    pDisable(GL_SCISSOR_TEST);
    pDisable(GL_STENCIL_TEST);
    pColorMask(1, 1, 1, 1);
    pClearColor(0, 0, 0, 0);
    if (s->unpack)
        glBindBuffer(GL_PIXEL_UNPACK_BUFFER, 0);
    pPixelStorei(GL_UNPACK_ALIGNMENT, 4);
    glActiveTexture(GL_TEXTURE0);
}

static void Switch(GLenum what, GLboolean on)
{
    if (on)
        pEnable(what);
    else
        pDisable(what);
}

static void PutBack(const Switches *s)
{
    int i;
    for (i = 0; i < UNITS; i++)
    {
        glActiveTexture(GL_TEXTURE0 + i);
        pBindTexture(GL_TEXTURE_2D, s->textures[i]);
        if (glBindSampler)
            glBindSampler(i, s->samplers[i]);
    }
    glActiveTexture(s->active);
    if (s->unpack)
        glBindBuffer(GL_PIXEL_UNPACK_BUFFER, s->unpack);
    pPixelStorei(GL_UNPACK_ALIGNMENT, s->align);
    glBindFramebuffer(GL_DRAW_FRAMEBUFFER, s->draw);
    glBindFramebuffer(GL_READ_FRAMEBUFFER, s->read);
    glBindVertexArray(s->vertices);
    glUseProgram(s->program);
    pViewport(s->view[0], s->view[1], s->view[2], s->view[3]);
    FastAfter();
    pScissor(s->scissor[0], s->scissor[1], s->scissor[2], s->scissor[3]);
    Switch(GL_BLEND, s->blend);
    Switch(GL_DEPTH_TEST, s->depth);
    Switch(GL_CULL_FACE, s->cull);
    Switch(GL_SCISSOR_TEST, s->cut);
    Switch(GL_FRAMEBUFFER_SRGB, s->srgb);
    Switch(GL_STENCIL_TEST, s->stencil);
    pColorMask(s->mask[0], s->mask[1], s->mask[2], s->mask[3]);
    pClearColor(s->clear[0], s->clear[1], s->clear[2], s->clear[3]);
}

/* ------------------------------------------------------------------ a frame */

/* what the camera sees of a plane as high as the water: X and Z from — to, where it looks and where it stands; far — how far off the farthest of it is */
static int Seen(float high, float lo[2], float hi[2], float middle[2], float stands[6], float *farthest)
{
    BYTE *view = PTRAT(GAME(VIEW), 0), *camera = view ? PTRAT(view, 0x1C0) : NULL, *lens = view ? PTRAT(view, 0x1A8) : NULL;
    const float *axes, *eye;
    float up, side;
    int i, k;
    if (!camera || !lens || !(F32AT(lens, 0xB4) > 0.1f) || !U32AT(view, 0x1A0))
        return 0;
    axes = (const float *)(camera + 0x40);
    eye = (const float *)(camera + 0x64);
    up = 1 / F32AT(lens, 0xB4);
    side = up * U32AT(view, 0x19C) / U32AT(view, 0x1A0);
    lo[0] = hi[0] = stands[0] = eye[0];
    lo[1] = hi[1] = stands[1] = eye[2];
    stands[2] = eye[1] - high;
    /* which way it looks along the water, and the half of the angle it sees that way (a corner of the picture sees more than the middle of its side) */
    {
        float flat = sqrtf(axes[6] * axes[6] + axes[8] * axes[8]);
        stands[3] = flat > 0.2f ? -axes[6] / flat : 0;
        stands[4] = flat > 0.2f ? -axes[8] / flat : 0;
        stands[5] = flat > 0.2f ? atanf(side / max(0.2f, flat - up * fabsf(axes[7]))) : 3.2f;
    }
    *farthest = 0;
    if (eye[1] - high > 900)
    {
        lo[0] = lo[1] = 1e9f;
        hi[0] = hi[1] = -1e9f;
    }
    for (i = 0; i < 5; i++)
    {
        float x = i == 4 ? 0 : i & 1 ? side : -side, y = i == 4 ? 0 : i & 2 ? up : -up, way[3], far_;
        for (k = 0; k < 3; k++)
            way[k] = axes[k] * x + axes[3 + k] * y - axes[6 + k];
        far_ = way[1] < -0.02f ? (high - eye[1]) / way[1] : 1e6f;
        if (!(far_ >= 0 && far_ <= ALL))
            far_ = ALL;
        *farthest = max(*farthest, far_);
        if (i == 4)
        {
            /* (a view along the water: more of it lies before him than behind) */
            float flat = sqrtf(way[0] * way[0] + way[2] * way[2]) * far_, less = flat > 3400 ? 3400 / flat : 1;
            middle[0] = eye[0] + way[0] * far_ * less;
            middle[1] = eye[2] + way[2] * far_ * less;
            break;
        }
        for (k = 0; k < 2; k++)
        {
            float at = eye[k * 2] + way[k * 2] * far_;
            lo[k] = min(lo[k], at);
            hi[k] = max(hi[k], at);
        }
    }
    for (k = 0; k < 2; k++)
    {
        lo[k] = max(lo[k] - 120, middle[k] - ALL / 2);
        hi[k] = min(hi[k] + 120, middle[k] + ALL / 2);
    }
    return 1;
}

/* the samples lie on the corners of the cells: half a step before the first is where the map begins */
static void WhereMap(GLint at, const WaterLevel *level)
{
    float w = (float)(level->columns * WATER_SIDE + 1), h = (float)(level->rows * WATER_SIDE + 1);
    glUniform4f(at, level->x - 10, level->z - 10, 1 / (w * 20), 1 / (h * 20));
}

/* the map of a level goes to the card */
static int Map(const WaterLevel *level)
{
    int w = level->columns * WATER_SIDE + 1, h = level->rows * WATER_SIDE + 1, r, c, k;
    float *data = (float *)HeapAlloc(GetProcessHeap(), 0, (SIZE_T)w * h * 16);
    if (!data)
        return 0;
    for (r = 0; r < h; r++)
        for (c = 0; c < w; c++)
            WaterSample(level, c, r, data + ((SIZE_T)r * w + c) * 4);
    for (k = 0; k < 8 && pGetError(); k++)
        ;
    pBindTexture(GL_TEXTURE_2D, g_map);
    pTexImage2D(GL_TEXTURE_2D, 0, GL_RGBA16F, w, h, 0, GL_RGBA, GL_FLOAT, data);
    HeapFree(GetProcessHeap(), 0, data);
    pTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, GL_LINEAR);
    pTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, GL_LINEAR);
    pTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_S, GL_CLAMP_TO_EDGE);
    pTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_T, GL_CLAMP_TO_EDGE);
    pTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAX_LEVEL, 0);
    return pGetError() == 0;
}

static void Ripple(const WaterLevel *level, const float middle[2], const WaterStir *stirs, int count, DWORD passed)
{
    static DWORD left;
    float one = RIPPLE_COVERS / RIPPLE_SIDE, from[MOST_STIRS * 4], to[MOST_STIRS * 4], at[2];
    int steps, i, s;
    g_ripple_alive = count ? 9000 : max(0, g_ripple_alive - (int)passed);
    if (!g_ripple_alive)
        return;
    left = min(left + passed, 64);
    steps = (int)(left / RIPPLE_STEP);
    left -= steps * RIPPLE_STEP;
    if (steps < 1 && count)
        steps = 1;
    at[0] = floorf(middle[0] / one + 0.5f) * one;
    at[1] = floorf(middle[1] / one + 0.5f) * one;
    glUseProgram(g_step);
    glBindVertexArray(g_empty);
    pDisable(GL_FRAMEBUFFER_SRGB);
    pViewport(0, 0, RIPPLE_SIDE, RIPPLE_SIDE);
    glUniform1i(g_st[0], 0);
    glUniform1i(g_st[1], 1);
    WhereMap(g_st[2], level);
    glActiveTexture(GL_TEXTURE0 + 1);
    pBindTexture(GL_TEXTURE_2D, g_map);
    glActiveTexture(GL_TEXTURE0);
    for (s = 0; s < steps; s++)
    {
        /* what moved goes its way in as many parts as there are steps */
        for (i = 0; i < count; i++)
        {
            const WaterStir *m = &stirs[i];
            float a = (float)s / steps, b = (float)(s + 1) / steps;
            from[i * 4] = m->from[0] + (m->to[0] - m->from[0]) * a;
            from[i * 4 + 1] = m->from[1] + (m->to[1] - m->from[1]) * a;
            from[i * 4 + 2] = m->foam;
            from[i * 4 + 3] = m->was + (m->now - m->was) * a;
            to[i * 4] = m->from[0] + (m->to[0] - m->from[0]) * b;
            to[i * 4 + 1] = m->from[1] + (m->to[1] - m->from[1]) * b;
            to[i * 4 + 2] = m->wide;
            to[i * 4 + 3] = m->was + (m->now - m->was) * b;
        }
        glBindFramebuffer(GL_FRAMEBUFFER, g_frame_ripples[1 - g_now]);
        pBindTexture(GL_TEXTURE_2D, g_ripples[g_now]);
        glUniform4f(g_st[3], at[0], at[1], RIPPLE_COVERS, RIPPLE_SIDE);
        glUniform4f(g_st[4], g_ripple_at[0], g_ripple_at[1], RIPPLE_COVERS, RIPPLE_SIDE);
        glUniform1i(g_st[5], count);
        if (count)
        {
            glUniform4fv(g_st[6], count, from);
            glUniform4fv(g_st[7], count, to);
        }
        pDrawArrays(GL_TRIANGLES, 0, 3);
        g_now = 1 - g_now;
        g_ripple_at[0] = at[0];
        g_ripple_at[1] = at[1];
    }
}

/* the pictures of the small waves for this moment: 640 cm of the ripples of a sea and of a pool, 3200 cm of its long waves (WaterWaves.At) */
static void Waves(const float *table, DWORD now)
{
    float ours[WATER_WAVES * 2 * 4];
    double seconds = (now % 3600000) / 1000.0;
    int k, i;
    pDisable(GL_FRAMEBUFFER_SRGB);
    pViewport(0, 0, WAVES_SIDE, WAVES_SIDE);
    glUseProgram(g_waves);
    glBindVertexArray(g_empty);
    for (k = 0; k < 2; k++)
    {
        double size = k ? 3200 : 640;
        for (i = 0; i < WATER_WAVES * 2; i++)
        {
            const float *w = table + (k * WATER_WAVES * 2 + i) * 4;
            int there = !k || i < WATER_WAVES;
            double kx = 6.283185307179586 * (there ? w[0] : 1) / size, kz = 6.283185307179586 * (there ? w[1] : 0) / size, r = sqrt(kx * kx + kz * kz);
            ours[i * 4] = (float)kx;
            ours[i * 4 + 1] = (float)kz;
            ours[i * 4 + 2] = there ? (float)fmod(w[3] - seconds * sqrt(981 * r + 74 * r * r * r), 6.283185307179586) : 0;
            ours[i * 4 + 3] = there ? w[2] : 0;
        }
        glUniform4fv(g_wv[0], WATER_WAVES * 2, ours);
        glUniform1f(g_wv[1], (float)(size / WAVES_SIDE));
        glBindFramebuffer(GL_FRAMEBUFFER, g_frame_waves[k]);
        pDrawArrays(GL_TRIANGLES, 0, 3);
        pBindTexture(GL_TEXTURE_2D, g_wave_pictures[k]);
        glGenerateMipmap(GL_TEXTURE_2D);
    }
}

typedef struct { int set, slot, cell, column, row; float x, z, away; } Due;

static int Nearer(const void *a, const void *b)
{
    const Due *l = (const Due *)a, *r = (const Due *)b;
    return l->away < r->away ? -1 : l->away > r->away;
}

static int BySet(const void *a, const void *b)
{
    const Due *l = (const Due *)a, *r = (const Due *)b;
    return l->set != r->set ? l->set - r->set : Nearer(a, b);
}

/* so far a view along the water is painted: the haze hides all past 97 m, and so far off are the corners of what is drawn (eck_camera.c) */
#define FARTHEST 12800.0f

/* smaller copies of the pictures for what is far, when the view goes far; back to one when it does not */
static void Smaller(int painted, unsigned turn)
{
    int set, k;
    for (set = 0; set < SETS * SETS; set++)
    {
        int plain = g_plain >> set & 1;
        /* (every other frame: what is near takes the picture itself) */
        if (!(g_found >> set & 1) || (!g_low && plain) || (g_low && !plain && (!(painted >> set & 1) || (turn + set) & 1)))
            continue;
        for (k = 0; k < 3; k++)
        {
            pBindTexture(GL_TEXTURE_2D, g_ours[set][k]);
            if (g_low == plain)
            {
                pTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAX_LEVEL, g_low ? 7 : 0);
                pTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, g_low ? GL_LINEAR_MIPMAP_LINEAR : GL_LINEAR);
                pTexParameterf(GL_TEXTURE_2D, 0x84FE, g_low ? 8.0f : 1.0f);     /* (a driver without it says an error, which is taken away) */
                pGetError();
            }
            if (g_low)
                glGenerateMipmap(GL_TEXTURE_2D);
        }
        g_plain = g_low ? g_plain & ~(1 << set) : g_plain | 1 << set;
    }
}

static void Paint(const WaterLevel *level, const float lo[2], const float hi[2], const float middle[2], const float stands[6], DWORD now, float light)
{
    static Due due[MOST_CELLS];
    static unsigned turn;
    static BYTE taken[SETS * SETS][CELLS * CELLS];
    int c, r, i, k, n = 0, texels = g_side / CELLS, set = -1, painted = 0, fresh_ = 0, past = g_low && level->open ? (int)(FARTHEST / 600) + 1 : 0;
    pViewport(0, 0, g_side, g_side);
    pEnable(GL_FRAMEBUFFER_SRGB);
    pEnable(GL_SCISSOR_TEST);
    glUseProgram(g_paint);
    glBindVertexArray(g_empty);
    glUniform1i(g_at[0], 0);
    glUniform1i(g_at[1], 1);
    glUniform1i(g_at[9], 2);
    glUniform1i(g_at[10], 3);
    WhereMap(g_at[2], level);
    glUniform3f(g_at[3], g_ripple_at[0], g_ripple_at[1], g_ripple_alive ? RIPPLE_COVERS : 0);
    glUniform1f(g_at[4], (now % 3600000) / 1000.0f);
    glUniform1f(g_at[7], light);
    glUniform4f(g_at[8], stands[0], stands[2], stands[1], g_low ? 1.0f : 0.0f);
    if (g_raw != (g_can_raw && DeepReady()))
    {
        /* (all of them anew) */
        g_raw = !g_raw;
        memset(g_slots, 0, sizeof g_slots);
    }
    glUniform1f(g_at[11], (float)g_raw);
    DeepRaw(g_raw);
    for (i = 0; i < 2; i++)
    {
        glActiveTexture(GL_TEXTURE0 + 2 + i);
        pBindTexture(GL_TEXTURE_2D, g_wave_pictures[i]);
    }
    glActiveTexture(GL_TEXTURE0 + 1);
    pBindTexture(GL_TEXTURE_2D, g_ripples[g_now]);
    glActiveTexture(GL_TEXTURE0);
    pBindTexture(GL_TEXTURE_2D, g_map);
    turn++;
    /* the cells with water that are seen; two so far from one another that they lie in one place of the pictures: the nearer one has it. (What is behind him has none: the sheets far before him would show it,
       and where that is a beach they are clear, and the haze is laid over them twice) */
    for (r = -past; r < level->rows + past; r++)
        for (c = -past; c < level->columns + past && n < MOST_CELLS; c++)
        {
            float x = level->x + c * 600, z = level->z + r * 600, away;
            Due *d = &due[n];
            int in = r >= 0 && c >= 0 && r < level->rows && c < level->columns;
            if (in && !level->cells[r * level->columns + c].samples)
                continue;
            if (!g_low && (x + 600 <= lo[0] || x >= hi[0] || z + 600 <= lo[1] || z >= hi[1] || fabsf(x + 300 - middle[0]) > ALL / 2 || fabsf(z + 300 - middle[1]) > ALL / 2))
                continue;
            away = d->away = sqrtf((x + 300 - stands[0]) * (x + 300 - stands[0]) + (z + 300 - stands[1]) * (z + 300 - stands[1]));
            if (g_low && away > FARTHEST)
                continue;
            if (g_low && away > 900)
            {
                /* (seen aslant the four sides of the view hold much that is beside it) */
                float beside = acosf(max(-1, min(1, ((x + 300 - stands[0]) * stands[3] + (z + 300 - stands[1]) * stands[4]) / away)));
                if (beside > stands[5] + 440 / away)
                    continue;
            }
            d->set = SlotOf(level, c, r, &d->column, &d->row);
            if (!(g_found >> d->set & 1))
                continue;
            d->slot = d->row * CELLS + d->column;
            d->cell = in ? r * level->columns + c + 1 : 0x100000 + (r + 64) * 1024 + c + 64;
            d->x = x;
            d->z = z;
            n++;
        }
    qsort(due, n, sizeof *due, Nearer);
    memset(taken, 0, sizeof taken);
    for (i = k = 0; i < n; i++)
    {
        const Due *d = &due[i];
        /* what is far moves a few times a second */
        int every = !g_low || d->away < 2800 ? 1 : d->away < 5200 ? 3 : 8, had = taken[d->set][d->slot];
        taken[d->set][d->slot] = 1;
        if (!had && (g_slots[d->set][d->slot] != d->cell || (turn + d->slot) % every == 0))
            due[k++] = *d;
    }
    n = k;
    qsort(due, n, sizeof *due, BySet);
    for (i = 0; i < n; i++)
    {
        const Due *d = &due[i];
        /* (the texels of a cell lie together, its rows go against Z: of a cell from z on the lowest row is the one at z + 600) */
        float x0 = d->x, x1 = d->x + 600, z0 = d->z, z1 = d->z + 600;
        int left, right, low, high, fresh = g_slots[d->set][d->slot] != d->cell;
        if (fresh && d->away > 2800 && fresh_++ > 36)
            continue;
        if (!g_low)
        {
            /* (from above: only the part that is seen) */
            x0 = max(x0, lo[0]);
            x1 = min(x1, hi[0]);
            z0 = max(z0, lo[1]);
            z1 = min(z1, hi[1]);
        }
        if (d->set != set)
        {
            set = d->set;
            painted |= 1 << set;
            glBindFramebuffer(GL_FRAMEBUFFER, g_frames[set]);
            glUniform3f(g_at[6], set % SETS * COVERS, (set / SETS + 1) * COVERS, ALL);
        }
        left = d->column * texels + (int)((x0 - d->x) / 600 * texels);
        right = d->column * texels + (int)ceilf((x1 - d->x) / 600 * texels);
        low = (CELLS - 1 - d->row) * texels + (int)((d->z + 600 - z1) / 600 * texels);
        high = (CELLS - 1 - d->row) * texels + (int)ceilf((d->z + 600 - z0) / 600 * texels);
        glUniform4f(g_at[5], d->x + 300, d->z + 300, COVERS, (float)g_side);
        pScissor(left, low, right - left, high - low);
        pDrawArrays(GL_TRIANGLES, 0, 3);
        g_slots[d->set][d->slot] = d->cell;
    }
    Smaller(painted, turn);
}

/* the level is another one: its pictures are to be found again */
void WaterDrawAnew(void)
{
    memset(g_pictures, 0, sizeof g_pictures);
    g_need = g_found = g_plain = 0;
    g_ripple_alive = 0;
}

int WaterDraw(const WaterLook *look, const WaterLevel *level, int anew, float high, float light, const WaterStir *stirs, int count, DWORD now, DWORD passed)
{
    Switches s;
    float lo[2], hi[2], middle[2], stands[6], farthest;
    static int told;
    if (g_ready < 0)
        return 0;
    if (!g_ready)
    {
        if (!Functions())
        {
            Log("water off functions-of-OpenGL");
            g_ready = -1;
            return 0;
        }
        Keep(&s);
        g_ready = Make(look) ? 1 : -1;
        PutBack(&s);
        Log("water draws=%d by %s", g_ready, (const char *)pGetString(GL_RENDERER));
        if (g_ready < 0)
            return 0;
    }
    Keep(&s);
    if (anew && !Map(level))
    {
        Log("water off map %dx%d", level->columns, level->rows);
        g_ready = -1;
    }
    if (g_ready > 0 && Pictures(level) && Seen(high, lo, hi, middle, stands, &farthest))
    {
        g_low = farthest > 5000;
        Ripple(level, g_low ? stands : middle, stirs, min(count, MOST_STIRS), passed);
        Waves(look->table, now);
        Paint(level, lo, hi, middle, stands, now, light);
        if (!told++)
        {
            GLenum e = pGetError();
            Log("water sees %.0f..%.0f x %.0f..%.0f%s", lo[0], hi[0], lo[1], hi[1], e ? " with an error" : "");
        }
    }
    PutBack(&s);
    return g_ready > 0;
}
