/*
 * One sees into the water (0.9.78, the user's point 80: «Добавь воде эффекты глубины»).
 *
 * The sheets of water are furniture of the kit's (GroundWater.cs), and the game draws them by its standard surface: till 0.9.77 all there was of their depth was painted on them - how deep the ground lies there by the
 * map of the level. A leg, a boat, a pile in the water were cut off at its surface, the bottom faded by one number for all colours, and where the game draws no ground (past 54 m) the sea turned grey.
 *
 * Here the shader of the sheets is changed on its way to the driver (eck_fast.c). Its lamps, its sun, their shadows and the scattered light stay the game's; what it makes of them is new. When the first
 * sheet of a picture is about to be drawn, all that is solid stands there already: the picture and its depth are copied, and for every dot the water knows what lies behind it and how far under the surface.
 *  - What lies there is seen bent by the waves, and through as much water as there is over it: red goes first, then green, blue last - sand is white at the edge, turquoise at a man's waist, blue farther out.
 *  - The water sends back light of its own, the more the deeper it is; over a shallow bottom the light plays.
 *  - It mirrors the sky that stands over it, clouds and all, the more the flatter one looks along it.
 *  - Far out it goes over into the sea of the sky's shader (eckSea), which goes on to the horizon: no edge between the two.
 * How it looks is written in Deep.glsl (src/Eck.Core/Levels): the view of the editor has the same water.
 * The pictures the module paints (eck_water_draw.c) tell of the foam, the light on the bottom, the damp sand, the depth and the lean of the waves then, not of a colour.
 *
 * Hair (0.9.80, the user: «Волосы под водой видны»). It lets some light through, so the game draws it after all that is solid, among the sheets of water themselves, and a sheet leaves no depth behind: SEEN,
 * the hair of whoever had his head under water lay on top of the sea in its full colour. Once a sheet stands in the picture, what of the hair is under the surface goes the way everything there does (Hair.glsl).
 *
 * The shader is known by its material: no other surface of the game with a colour, a relief and a gloss has an opacity that falls with the angle too, and the numbers it falls by are the kit's (GroundWater.Material: by 0.02, five times as steep as usual).
 */
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <gl/GL.h>
#include <math.h>
#include <stdlib.h>
#include <string.h>
#include "eck_air.h"
#include "eck_deep.h"
#include "eck_water.h"

#define PICTURES 0x49ACB0       /* how many it draws side by side, less one */
#define PICTURE_AT 0x49ACD0     /* the place of each: x, y, width, height */
#define PICTURE_LENS 0x49AD10   /* its projection */

typedef char GLchar;
typedef ptrdiff_t GLsizeiptr, GLintptr;
#define GL_UNIFORM_BUFFER 0x8A11
#define GL_UNIFORM_BUFFER_BINDING 0x8A28
#define GL_COPY_WRITE_BUFFER 0x8F37
#define GL_DYNAMIC_DRAW 0x88E8
#define GL_TEXTURE0 0x84C0
#define GL_ACTIVE_TEXTURE 0x84E0
#define GL_CLAMP_TO_EDGE 0x812F
#define GL_TEXTURE_MAX_LEVEL 0x813D
#define GL_FRAMEBUFFER 0x8D40
#define GL_DRAW_FRAMEBUFFER 0x8CA9
#define GL_DRAW_FRAMEBUFFER_BINDING 0x8CA6
#define GL_COLOR_ATTACHMENT0 0x8CE0
#define GL_DEPTH_ATTACHMENT 0x8D00
#define GL_RENDERBUFFER 0x8D41
#define GL_RENDERBUFFER_BINDING 0x8CA7
#define ATTACHED_KIND 0x8CD0
#define ATTACHED_NAME 0x8CD1
#define GL_TEXTURE_COMPARE_MODE 0x884C

#define NEW(F) \
    F(void, GenBuffers, (GLsizei, GLuint *)) F(void, BindBuffer, (GLenum, GLuint)) F(void, BufferData, (GLenum, GLsizeiptr, const void *, GLenum)) F(void, BufferSubData, (GLenum, GLintptr, GLsizeiptr, const void *)) \
    F(void, BindBufferBase, (GLenum, GLuint, GLuint)) F(GLuint, GetUniformBlockIndex, (GLuint, const GLchar *)) F(void, UniformBlockBinding, (GLuint, GLuint, GLuint)) F(void, ActiveTexture, (GLenum)) \
    F(GLint, GetUniformLocation, (GLuint, const GLchar *)) F(void, ProgramUniform1i, (GLuint, GLint, GLint)) F(void, GetFramebufferAttachmentParameteriv, (GLenum, GLenum, GLenum, GLint *)) \
    F(void, BindRenderbuffer, (GLenum, GLuint)) F(void, GetRenderbufferParameteriv, (GLenum, GLenum, GLint *)) F(void, BindSampler, (GLuint, GLuint)) \
    F(void, CopyImageSubData, (GLuint, GLenum, GLint, GLint, GLint, GLint, GLuint, GLenum, GLint, GLint, GLint, GLint, GLsizei, GLsizei, GLsizei))
#define OLD(F) \
    F(GLboolean, IsEnabled, (GLenum)) F(void, Enable, (GLenum)) F(void, Disable, (GLenum)) F(void, GetIntegerv, (GLenum, GLint *)) F(void, GenTextures, (GLsizei, GLuint *)) F(void, BindTexture, (GLenum, GLuint)) F(void, TexParameteri, (GLenum, GLenum, GLint)) F(GLenum, GetError, (void)) \
    F(void, TexImage2D, (GLenum, GLint, GLint, GLsizei, GLsizei, GLint, GLenum, GLenum, const void *)) F(void, GetTexLevelParameteriv, (GLenum, GLint, GLenum, GLint *))
#define DECLARE(type, name, args) static type(APIENTRY *p##name) args;
NEW(DECLARE)
OLD(DECLARE)

static int g_ready;             /* 1 - it can be done, -1 - it cannot: the water looks as it did */

static int Functions(void)
{
    static int there;
    HMODULE gl = GetModuleHandleW(L"opengl32.dll");
    PROC(WINAPI *of)(LPCSTR);
    if (there)
        return there > 0;
    there = -1;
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
    there = 1;
    return 1;
}

/* ------------------------------------------------------------------ the words */

#define LENS_BINDING 14
#define UNIT_DEEP 20            /* units of pictures the game has no use for */
#define UNIT_BACK 21

/* for each of the pictures side by side its place and what turns a dot of it into a direction; the camera's axes; how a depth becomes a way ahead, and whether the pictures of the water tell of its depth */
static const char Block[] = "uniform sampler2D eckDeepTex, eckBackTex;\n"
                            "layout(std140) uniform EckLens { vec4 eckAt[4], eckLens[4], eckAxes[3], eckZ; };\n"
                            "#define eckFrom ViewPos.xyz\n";

static const char *Look(void)
{
    static const char *text;
    if (!text && (text = LookText("DEEP", Block)) == NULL)
        text = "";
    return text;
}

static char *Put(char *to, const char *what)
{
    SIZE_T n = strlen(what);
    memcpy(to, what, n + 1);
    return to + n;
}

/* The game reckons its scattered light by cells, and for those of a sea two cells and more from the land it reckons none: from above the water was dark in squares there (0.9.79, the user's point 88). Where a sea has
   less of it than the open sea beside has, 0.7 of the light of the open sky, it gets that much (seen by colours: 0.6 ... 0.8 out in the open, more by a cliff in the sun, nothing in those cells) */
#define SEA_LIT "vec3 eckHad = ref * 4.0, eckHas = max(eckHad, eckUp.rgb * (0.7 * eckRest.y)); "

char *DeepShader(const char *text)
{
    /* what is put where: before a piece of the game's text (0), or after it (1); all of them have to be there, once */
    static const struct { const char *at; int after; const char *what; } Changes[] = {
        {"void main()", 0, NULL},
        {"smp = texture(DifTex, vrTex);", 1, " vec4 eckRaw = smp; vec2 eckRest = vec2(0.0); bool eckWet = eckZ.z > 0.5 && abs(abs(OpcFll.y) - 9.0) < 0.01 && abs(OpcFll.z - 0.02004) < 0.0004;"},
        {"Gloss = 1.0 - MatSpc.w * texture(GlsTex, vrTex).r;", 1, " if (eckWet) { eckRest = texture(GlsTex, vrTex).rg; Gloss = eckRough(vrPos.xyz, eckRaw.r); }"},
        {"diffuse.rgb = diffuse.rgb * difCol;", 0, "vec3 eckLit = diffuse.rgb; "},
        {"spc += ref * f0;", 0, "vec3 eckShone = spc; "},
        {"FragColor = diffuse;", 1, " if (eckWet) { " SEA_LIT "FragColor = eckWater(vrPos.xyz, nrm, eckRaw, eckRest, eckLit + eckHas - eckHad, eckShone, eckHas * 0.25, ECK_PICTURE); }"},
    };
    enum { COUNT = sizeof Changes / sizeof Changes[0] };
    const char *at[COUNT], *p = text;
    char *out, *to;
    int i, k;
    if (g_ready < 0 || !strstr(text, "* OpcFll.y) * OpcFll.z;") || !strstr(text, "uniform sampler2D NrmTex;") || !strstr(text, "uniform sampler2D GlsTex;") || strstr(text, "DspTex") || strstr(text, "eckWater(") || !*Look())
        return NULL;
    for (i = 0; i < COUNT; i++)
        if ((at[i] = strstr(text, Changes[i].at)) == NULL || strstr(at[i] + 1, Changes[i].at))
            return NULL;
    if ((out = (char *)malloc(strlen(text) + strlen(AirText()) + strlen(SkyText()) + strlen(Look()) + 3000)) == NULL)
        return NULL;
    for (to = out;;)
    {
        for (k = -1, i = 0; i < COUNT; i++)
            if (at[i] >= p && (k < 0 || at[i] < at[k]))
                k = i;
        if (k < 0)
            break;
        i = (int)(at[k] - p) + (Changes[k].after ? (int)strlen(Changes[k].at) : 0);
        memcpy(to, p, i);
        to += i;
        *to = 0;
        p += i;
        if (Changes[k].what)
            to = Put(to, Changes[k].what);
        else
        {
            if (!strstr(text, "EckAir"))
                to = Put(to, AirText());
            to = Put(to, SkyText());
            to = Put(to, Look());
            to = Put(to, strstr(text, "uniform int PassIdx") ? "#define ECK_PICTURE (PassIdx & 3)\n" : "#define ECK_PICTURE 0\n");
        }
        at[k] = text - 1;
    }
    Put(to, p);
    return out;
}

/* the surface of the water over somebody's head, 1 - it is there and painted already, 1 - a sea, 0 - a pool */
#define HAIR_BINDING 15
static const char HairBlock[] = "layout(std140) uniform EckHair { vec4 eckOver; };\n";
static const char HairUnder[] = " FragColor = eckDrowned(FragColor, vrPos.xyz, ViewPos.xyz, eckOver);";

static const char *HairLook(void)
{
    static const char *text;
    if (!text && (text = LookText("HAIR", HairBlock)) == NULL)
        text = "";
    return text;
}

char *HairShader(const char *text)
{
    static const char Known[] = "b = 1.5 + dot(vwr, nrm) * 0.75;", Last[] = "FragColor = diffuse;";
    const char *main_ = strstr(text, "void main()"), *last = strstr(text, Last);
    char *out, *to;
    if (g_ready < 0 || !main_ || !last || last < main_ || strstr(last + 1, Last) || !strstr(text, Known) || !strstr(text, "in vec4 vrPos;") || strstr(text, "EckHair") || !*HairLook())
        return NULL;
    if ((out = (char *)malloc(strlen(text) + strlen(HairLook()) + sizeof HairUnder + 1)) == NULL)
        return NULL;
    memcpy(out, text, main_ - text);
    to = Put(out + (main_ - text), HairLook());
    last += sizeof Last - 1;
    memcpy(to, main_, last - main_);
    to = Put(to + (last - main_), HairUnder);
    Put(to, last);
    return out;
}

int HairLinked(unsigned program)
{
    GLuint at;
    static int said;
    if (!Functions() || (at = pGetUniformBlockIndex(program, "EckHair")) == 0xFFFFFFFFu)
        return 0;
    pUniformBlockBinding(program, at, HAIR_BINDING);
    if (!said++)
        Log("deep hair program=%u", program);
    return 1;
}

static int g_programs;
int DeepLinked(unsigned program)
{
    GLuint at;
    GLint deep, back;
    if (!Functions())
        return 0;
    at = pGetUniformBlockIndex(program, "EckLens");
    if (at == 0xFFFFFFFFu)
        return 0;
    pUniformBlockBinding(program, at, LENS_BINDING);
    deep = pGetUniformLocation(program, "eckDeepTex");
    back = pGetUniformLocation(program, "eckBackTex");
    if (deep >= 0)
        pProgramUniform1i(program, deep, UNIT_DEEP);
    if (back >= 0)
        pProgramUniform1i(program, back, UNIT_BACK);
    if (!g_programs++)
        Log("deep water program=%u", program);
    return 1;
}

/* ------------------------------------------------------------------ what lies behind the water */

static struct { float at[4][4], lens[4][4], axes[3][4], z[4]; } g_lens;
static GLuint g_buffer, g_deep, g_back;
static int g_size[2];
static int g_copied;            /* for the picture that is drawn now */
static int g_raw;

int DeepReady(void) { return g_ready > 0 && AirHooked(); }

void DeepRaw(int raw) { g_raw = raw; }

void DeepFrame(BYTE *lens)
{
    BYTE *camera = lens ? PTRAT(lens, 0x50) : NULL;
    int i, k;
    g_copied = 0;
    if (g_ready < 0 || !camera || !g_programs)
        return;
    for (i = 0; i < 4; i++)
    {
        /* (one picture alone is the first of them all) */
        const int n = i <= *(int *)GAME(PICTURES) ? i : 0, *at = (const int *)GAME(PICTURE_AT) + n * 4;
        const float *m = (const float *)GAME(PICTURE_LENS) + n * 16;
        for (k = 0; k < 4; k++)
            g_lens.at[i][k] = (float)at[k];
        g_lens.lens[i][0] = fabsf(m[0]) > 1e-4f ? 1 / m[0] : 1;
        g_lens.lens[i][1] = fabsf(m[5]) > 1e-4f ? 1 / m[5] : 1;
        g_lens.lens[i][2] = m[8];
        g_lens.lens[i][3] = m[9];
        if (!i)
            g_lens.z[0] = m[10], g_lens.z[1] = m[14];
    }
    for (i = 0; i < 3; i++)
        memcpy(g_lens.axes[i], camera + 0x40 + i * 12, 12);
}

static void Off(const char *why, int what)
{
    g_ready = -1;
    g_raw = 0;
    Log("deep water off reason=%s %X", why, what);
}

/* the picture and its depth of the frame buffer that is drawn into, as they are now, into two of ours */
static int Copy(void)
{
    static GLint frame_was = -1, depth, colour, kinds[2], form[2];
    GLint frame = 0, active = 0, was = 0, w = 0, h = 0, samples = 0;
    GLenum wrong;
    int i;
    for (i = 0; i < 8 && pGetError(); i++)
        ;
    pGetIntegerv(GL_DRAW_FRAMEBUFFER_BINDING, &frame);
    if (!frame)
        return -1;
    pGetIntegerv(GL_ACTIVE_TEXTURE, &active);
    pActiveTexture(GL_TEXTURE0 + UNIT_DEEP);
    pGetFramebufferAttachmentParameteriv(GL_DRAW_FRAMEBUFFER, GL_DEPTH_ATTACHMENT, ATTACHED_KIND, &kinds[0]);
    pGetFramebufferAttachmentParameteriv(GL_DRAW_FRAMEBUFFER, GL_DEPTH_ATTACHMENT, ATTACHED_NAME, &depth);
    pGetFramebufferAttachmentParameteriv(GL_DRAW_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, ATTACHED_KIND, &kinds[1]);
    pGetFramebufferAttachmentParameteriv(GL_DRAW_FRAMEBUFFER, GL_COLOR_ATTACHMENT0, ATTACHED_NAME, &colour);
    if (kinds[0] != GL_RENDERBUFFER || kinds[1] != GL_TEXTURE || !depth || !colour)
    {
        pActiveTexture(active);
        Off("buffers", kinds[0] << 16 | kinds[1]);
        return 0;
    }
    pBindTexture(GL_TEXTURE_2D, (GLuint)colour);
    pGetTexLevelParameteriv(GL_TEXTURE_2D, 0, GL_TEXTURE_WIDTH, &w);
    pGetTexLevelParameteriv(GL_TEXTURE_2D, 0, GL_TEXTURE_HEIGHT, &h);
    if (frame != frame_was || w != g_size[0] || h != g_size[1])
    {
        pGetTexLevelParameteriv(GL_TEXTURE_2D, 0, 0x1003, &form[1]);     /* its inner format */
        pGetIntegerv(GL_RENDERBUFFER_BINDING, &was);
        pBindRenderbuffer(GL_RENDERBUFFER, (GLuint)depth);
        pGetRenderbufferParameteriv(GL_RENDERBUFFER, 0x8D44, &form[0]);
        pGetRenderbufferParameteriv(GL_RENDERBUFFER, 0x8CAB, &samples);
        pBindRenderbuffer(GL_RENDERBUFFER, (GLuint)was);
        if (samples > 1 || w < 16 || h < 16)
        {
            pActiveTexture(active);
            Off("samples", samples);
            return 0;
        }
        if (!g_deep)
            pGenTextures(1, &g_deep), pGenTextures(1, &g_back);
        pBindTexture(GL_TEXTURE_2D, g_deep);
        pTexImage2D(GL_TEXTURE_2D, 0, form[0], w, h, 0, GL_DEPTH_COMPONENT, GL_UNSIGNED_INT, NULL);
        pTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, GL_NEAREST);
        pTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, GL_NEAREST);
        pTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_COMPARE_MODE, GL_NONE);
        pBindTexture(GL_TEXTURE_2D, g_back);
        pTexImage2D(GL_TEXTURE_2D, 0, form[1], w, h, 0, GL_RGB, GL_UNSIGNED_BYTE, NULL);
        pTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MIN_FILTER, GL_LINEAR);
        pTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAG_FILTER, GL_LINEAR);
        for (i = 0; i < 2; i++)
        {
            pBindTexture(GL_TEXTURE_2D, i ? g_back : g_deep);
            pTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_S, GL_CLAMP_TO_EDGE);
            pTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_WRAP_T, GL_CLAMP_TO_EDGE);
            pTexParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAX_LEVEL, 0);
        }
        frame_was = frame;
        g_size[0] = w;
        g_size[1] = h;
    }
    pCopyImageSubData((GLuint)depth, GL_RENDERBUFFER, 0, 0, 0, 0, g_deep, GL_TEXTURE_2D, 0, 0, 0, 0, w, h, 1);
    pCopyImageSubData((GLuint)colour, GL_TEXTURE_2D, 0, 0, 0, 0, g_back, GL_TEXTURE_2D, 0, 0, 0, 0, w, h, 1);
    pBindTexture(GL_TEXTURE_2D, g_deep);
    pBindSampler(UNIT_DEEP, 0);
    pActiveTexture(GL_TEXTURE0 + UNIT_BACK);
    pBindTexture(GL_TEXTURE_2D, g_back);
    pBindSampler(UNIT_BACK, 0);
    pActiveTexture(active);
    if ((wrong = pGetError()) != 0)
    {
        Off("copy", (int)wrong);
        return 0;
    }
    if (!g_ready)
        Log("deep water on %dx%d depth=%X colour=%X", w, h, form[0], form[1]);
    g_ready = 1;
    return 1;
}

void DeepBehind(void)
{
    GLint was = 0;
    if (g_copied || g_ready < 0 || !Functions())
        return;
    g_copied = 1;
    g_lens.z[2] = 0;
    if (Copy() > 0 && g_raw)
        g_lens.z[2] = 1;
    if (!g_buffer)
    {
        pGetIntegerv(GL_UNIFORM_BUFFER_BINDING, &was);
        pGenBuffers(1, &g_buffer);
        pBindBuffer(GL_COPY_WRITE_BUFFER, g_buffer);
        pBufferData(GL_COPY_WRITE_BUFFER, sizeof g_lens, &g_lens, GL_DYNAMIC_DRAW);
        pBindBufferBase(GL_UNIFORM_BUFFER, LENS_BINDING, g_buffer);
        pBindBuffer(GL_UNIFORM_BUFFER, (GLuint)was);
        return;
    }
    pBindBuffer(GL_COPY_WRITE_BUFFER, g_buffer);
    pBufferSubData(GL_COPY_WRITE_BUFFER, 0, sizeof g_lens, &g_lens);
}

/* The game draws the face of a sheet alone, and that looks up. Who is in the water sees the other */
int DeepSides(void)
{
    if (AirNow()->on < 1.5f || g_ready < 0 || !Functions() || !pIsEnabled(GL_CULL_FACE))
        return 0;
    pDisable(GL_CULL_FACE);
    return 1;
}

void DeepSidesBack(void) { pEnable(GL_CULL_FACE); }

void DeepHair(const BYTE *thing)
{
    static GLuint buffer;
    static float told[4];
    float over[4] = {0}, bottom;
    const float *at = thing ? (const float *)(thing + 0x20) : NULL;       /* (the middle of the hair; NULL - somebody in a window of the game) */
    GLint was = 0;
    int kind;
    if (g_ready < 0 || !Functions())
        return;
    if (at && g_copied && g_lens.z[2] > 0 && (kind = WaterSheet(at[0], at[2], &over[0], &bottom)) != 0 && at[1] < over[0] + 60)
    {
        over[1] = 1;
        over[2] = kind == 2 ? 1.0f : 0.0f;
    }
    else
        over[0] = 0;
    if (buffer && !memcmp(told, over, sizeof told))
        return;
    memcpy(told, over, sizeof told);
    if (!buffer)
    {
        pGetIntegerv(GL_UNIFORM_BUFFER_BINDING, &was);
        pGenBuffers(1, &buffer);
        pBindBuffer(GL_COPY_WRITE_BUFFER, buffer);
        pBufferData(GL_COPY_WRITE_BUFFER, sizeof told, told, GL_DYNAMIC_DRAW);
        pBindBufferBase(GL_UNIFORM_BUFFER, HAIR_BINDING, buffer);
        pBindBuffer(GL_UNIFORM_BUFFER, (GLuint)was);
        return;
    }
    pBindBuffer(GL_COPY_WRITE_BUFFER, buffer);
    pBufferSubData(GL_COPY_WRITE_BUFFER, 0, sizeof told, told);
}
