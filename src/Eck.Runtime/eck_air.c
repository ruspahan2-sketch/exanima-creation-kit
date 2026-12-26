/*
 * The haze of the open air in the views from behind and out of the eyes (0.9.78, the user's point 78).
 *
 * The game has a fog under an open sky, but its camera hangs 20 m over him and never sees far into it. Looking along the ground (SEEN: the user's own picture of the island):
 *  - its colour is one for the whole picture, and half of it is the scattered light at the place of the thing itself: a tower in the shade ends in a dark fog, the sky beside it in a light one, so what should
 *    have gone into the haze stood there as a dark cut-out;
 *  - the black backs of the walls (their shader says "FragColor = MatEmi" and nothing else) have none at all: through the door of a house whose rooms are not drawn any more, fifty metres off, one saw a
 *    pitch black hole.
 *
 * Here one haze is laid over everything: what a thing at some place sends is left by exp(-(as much haze as lies on the way)), the rest is the colour the haze has that way - lighter round the sun -, and the sky
 * behind goes into the same colour at its edge. It lies on the ground and thins out upwards, so towers and the crowns of trees stand out of it and a sea ends in mist. How far one sees is the number of the level's
 * weather («Туман, м»). It costs less than what it takes the place of.
 *
 * The shaders of the game are changed on their way to the driver (eck_fast.c), the numbers go to all of them at once, by one block. In the game's own view they do what they always did.
 * What the haze and the sky are is written in Air.glsl and Sky.glsl (src/Eck.Core/Levels): the free camera of the editor shows the same.
 *
 * The eye itself may be in the water (0.9.81): over his shoulder, or out of his eyes, where the sea is over his head. SEEN: there was no water at all then, the bottom lay dry as a desert under the sky. The haze is the
 * water itself there: its colour, lighter upwards, red gone first, and after some twenty metres nothing is left of a thing; no sky stands behind it, and the surface is seen from below (eckUnder of Deep.glsl).
 */
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <gl/GL.h>
#include <math.h>
#include <stdlib.h>
#include <string.h>
#include "eck_air.h"
#include "eck_water.h"
#include "eck_far.h"
#include "eck_camera.h"
#include "eck_deep.h"
#include "eck_hide.h"
#include "eck_open.h"
#include "eck_ground.h"

typedef char GLchar;
typedef ptrdiff_t GLsizeiptr, GLintptr;
#define GL_UNIFORM_BUFFER 0x8A11
#define GL_UNIFORM_BUFFER_BINDING 0x8A28
#define GL_COPY_WRITE_BUFFER 0x8F37
#define GL_DYNAMIC_DRAW 0x88E8

#define NEW(F) \
    F(void, GenBuffers, (GLsizei, GLuint *)) F(void, BindBuffer, (GLenum, GLuint)) F(void, BufferData, (GLenum, GLsizeiptr, const void *, GLenum)) F(void, BufferSubData, (GLenum, GLintptr, GLsizeiptr, const void *)) \
    F(void, BindBufferBase, (GLenum, GLuint, GLuint)) F(GLuint, GetUniformBlockIndex, (GLuint, const GLchar *)) F(void, UniformBlockBinding, (GLuint, GLuint, GLuint))
#define DECLARE(type, name, args) static type(APIENTRY *p##name) args;
NEW(DECLARE)
static void(APIENTRY *pGetIntegerv)(GLenum, GLint *);

static int Functions(void)
{
    static int there;
    HMODULE gl = GetModuleHandleW(L"opengl32.dll");
    PROC(WINAPI *of)(LPCSTR);
    if (there)
        return there > 0;
    there = -1;
    if (!gl || (of = (PROC(WINAPI *)(LPCSTR))GetProcAddress(gl, "wglGetProcAddress")) == NULL || (pGetIntegerv = (void(APIENTRY *)(GLenum, GLint *))GetProcAddress(gl, "glGetIntegerv")) == NULL)
        return 0;
#define TAKE(type, name, args) \
    if ((p##name = (type(APIENTRY *) args)of("gl" #name)) == NULL) \
        return 0;
    NEW(TAKE)
    there = 1;
    return 1;
}

/* ------------------------------------------------------------------ the haze itself */

static const char Block[] = "layout(std140) uniform EckAir { vec4 eckEye, eckSun, eckAway, eckTowards, eckShine, eckEnds, eckLight, eckAbove, eckMore, eckUp, eckSide; };\n";

/* a text within the module (eck_looks.rc), after `before`, without its remarks */
char *LookText(const char *name, const char *before)
{
    HMODULE me = NULL;
    HRSRC at;
    const char *p, *end;
    char *out, *to;
    DWORD n;
    if (!GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS | GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT, (LPCWSTR)(void *)LookText, &me) || (at = FindResourceA(me, name, MAKEINTRESOURCEA(10))) == NULL ||
        (p = (const char *)LockResource(LoadResource(me, at))) == NULL || (out = (char *)malloc(strlen(before) + (n = SizeofResource(me, at)) + 2)) == NULL)
        return NULL;
    memcpy(out, before, strlen(before));
    for (to = out + strlen(before), end = p + n; p < end; p++)
    {
        if (*p == '/' && p + 1 < end && p[1] == '/')
            while (p < end && *p != '\n')
                p++;
        if (p < end && *p != '\r')
            *to++ = *p;
    }
    *to++ = '\n';
    *to = 0;
    return out;
}

const char *AirText(void)
{
    static const char *text;
    if (!text && (text = LookText("AIR", Block)) == NULL)
        text = "";
    return text;
}

const char *SkyText(void)
{
    static const char *text;
    if (!text && (text = LookText("SKY", "")) == NULL)
        text = "";
    return text;
}

/* ------------------------------------------------------------------ the numbers */

static Air g_air;               /* on = 0: nothing of ours */
static GLuint g_buffer;

const Air *AirNow(void) { return &g_air; }

static float Linear(float c) { return c <= 0.04045f ? c / 12.92f : powf((c + 0.055f) / 1.055f, 2.4f); }

/* a colour of the fog as the game makes it: by the tint, twice, linear */
static void Fog(float out[3], BYTE *env, int at, float times)
{
    int i;
    for (i = 0; i < 3; i++)
        out[i] = Linear(F32AT(env, at + i * 4) * F32AT(env, 0x44 + i * 4) * 2) * times;
}

#define THICK 2400.0f           /* so high the haze is thinner by e, cm */
#define CLEAR 900.0f            /* round him there is none, cm */
#define CLEAR_WITHIN 3500.0f    /* the same in a room: the light of day does not hang in a crypt */
#define LEFT_AT_ITS_END 3.7f    /* -ln of what is left of a thing at the number the weather gives */
#define AS_LIGHT 0.80f          /* of the colour of the sky's edge */
#define RIM 600                 /* so near the edge of the ground a wave may let one see past its last cell, cm (OpenAir.Rim) */

/* The light of the open air as the editor's view has it (Renderer.Sky.cs: fitted to pictures of the game), where all of the sky is seen; up - what faces it, a wall: 0 */
static void OpenLight(float out[3], const BYTE *env, const float *sun, float up)
{
    float gi[3], a = 0, lift;
    int i;
    for (i = 0; i < 3; i++)
    {
        gi[i] = min(1, ((F32AT(env, 0xAC + i * 4) * 0.19f + F32AT(env, 0x9C + i * 4) * 0.38f) * (1 + 1.1f * up) + sun[i] * 0.0218f) * 0.85f);
        a += gi[i] * gi[i];
    }
    a = min(1, sqrtf(a));
    lift = (1 - a) * (1 - a) * 0.08f / (a + 0.035f) + a;
    for (i = 0; i < 3; i++)
        out[i] = gi[i] * F32AT(env, 0xD4 + i * 4) * 15 * lift;
}

#define IN_WATER 2.0f           /* `on`, when the eye is in the water */
#define WATER_SIGHT 1300.0f     /* so far it goes till 1/e of a thing is left there, cm */
#define WATER_CLEAR 60.0f       /* the water about the eye that takes nothing yet, cm */
#define WATER_THIN 1e-7f        /* the haze of the water does not thin out upwards (not 0: it is divided by) */
#define DOWN 0.6f               /* so much of what a sea sends back is its colour looking down in it */
#define UPWARDS 2.6f            /* and looking up */

/* The eye is in the water: the light there comes from above, and it is what the sea sends back out of itself (eckDeep of Sky.glsl), or a pool */
static void InWater(Air *a)
{
    static const float Sea[3] = {0.030f, 0.135f, 0.175f}, Pool[3] = {0.070f, 0.105f, 0.075f}, White[3] = {0.10f, 0.16f, 0.15f};
    float sheet, bottom, all;
    int kind = WaterSheet(a->eye[0], a->eye[2], &sheet, &bottom), i;
    if (!a->on || !kind || a->eye[1] >= sheet || a->eye[1] < bottom - 40)
        return;
    all = (a->above[0] + a->above[1] + a->above[2]) / 3 * 0.55f + (a->away[0] + a->away[1] + a->away[2]) / 3 * 0.35f + (a->light[0] + a->light[1] + a->light[2]) / 3 * 0.02f;
    a->on = IN_WATER;
    for (i = 0; i < 3; i++)
    {
        const float own = (kind == 2 ? Sea : Pool)[i] * all;
        a->away[i] = own * DOWN;
        a->towards[i] = own * UPWARDS;
        a->shine[i] = White[i] * all;
    }
    a->dense = 1 / WATER_SIGHT;
    a->thin = WATER_THIN;
    a->begins = WATER_CLEAR;
    a->base = sheet;
    a->sea = -1e9f;
}

static void Reckon(Air *a, BYTE *env, const float *eye, int ours)
{
    BYTE *sun = PTRAT(env, 0xF8);
    float far_ = F32AT(env, 0x58) * F32AT(env, 0x58) * F32AT(env, 0x318) + 100, sum, clouds = (F32AT(env, 0x22C) - 0.2f) / 2.4f;
    int i;
    memset(a, 0, sizeof *a);
    if (!sun)
        return;
    a->on = (float)ours;
    a->open = 1;
    a->wind = F32AT(env, 0x110);
    GroundHalf(a->land);
    for (i = 0; i < 2; i++)
        a->land[i] = max(0, a->land[i] - RIM);
    memcpy(a->eye, eye, 12);
    memcpy(a->sun, sun + 0x88, 12);
    memcpy(a->light, sun + 0x1D8, 12);
    a->clouds = max(0, min(1, clouds));
    a->night = F32AT(env, 0x10C) < 0.5f ? 1.0f : 0.0f;
    a->clock = (float)(GetTickCount64() % 100000000) / 1000;
    Fog(a->away, env, 0x174, AS_LIGHT);
    Fog(a->towards, env, 0x180, AS_LIGHT);
    for (i = 0; i < 3; i++)
        a->above[i] = F32AT(env, 0xAC + i * 4) + F32AT(env, 0x9C + i * 4) * 0.15f;
    /* (the glow round the sun is as strong as its light, but not stronger than the haze can hold) */
    sum = a->light[0] + a->light[1] + a->light[2];
    for (i = 0; i < 3; i++)
        a->shine[i] = a->light[i] / (1 + sum * 0.4f) * (1 - 0.75f * a->clouds) * (a->night > 0.5f ? 0.03f : 0.13f);
    a->dense = LEFT_AT_ITS_END / max(1500, far_);
    a->thin = 1 / THICK;
    a->sea = WaterSea();
    a->base = a->sea > -1e8f ? a->sea : 0;
    {
        /* (over the threshold it goes slowly) */
        static float within;
        static ULONGLONG last;
        ULONGLONG now = GetTickCount64();
        float want = ours && !OpenHere(eye) ? 1.0f : 0.0f, step = now - last > 1000 ? 1.0f : (now - last) / 800.0f;
        within = want > within ? min(want, within + step) : max(want, within - step);
        last = now;
        a->begins = min(CLEAR, far_ * 0.1f) * (1 - within) + CLEAR_WITHIN * within;
    }
    OpenLight(a->up, env, a->light, 1);
    OpenLight(a->side, env, a->light, 0);
    /* (what the game draws ends at 97 m; with the light copies one sees three times as far: eck_far.c. It opens slowly) */
    {
        static float end = 9700;
        static ULONGLONG last;
        ULONGLONG now = GetTickCount64();
        float want = max(9700, FarEnd());
        end = want < end || now - last > 1000 ? want : min(want, end + (now - last) * 9.0f);
        last = now;
        a->end[0] = end * 0.78f;
        a->end[1] = end;
    }
    InWater(a);
}

void AirFrame(BYTE *env, const float *eye, int ours)
{
    static Air told;
    GLint was = 0;
    if (!Functions())
        return;
    if (env && eye)
        Reckon(&g_air, env, eye, ours);
    else
        memset(&g_air, 0, sizeof g_air);
    if (!g_buffer)
    {
        /* (binding a place of a kind changes what is bound for the kind itself: the game goes on writing into its own there) */
        pGetIntegerv(GL_UNIFORM_BUFFER_BINDING, &was);
        pGenBuffers(1, &g_buffer);
        pBindBuffer(GL_COPY_WRITE_BUFFER, g_buffer);
        pBufferData(GL_COPY_WRITE_BUFFER, sizeof g_air, &g_air, GL_DYNAMIC_DRAW);
        pBindBufferBase(GL_UNIFORM_BUFFER, AIR_BINDING, g_buffer);
        pBindBuffer(GL_UNIFORM_BUFFER, (GLuint)was);
        told = g_air;
        Log("air on");
        return;
    }
    if (!g_air.open && !told.open)
        return;
    pBindBuffer(GL_COPY_WRITE_BUFFER, g_buffer);
    pBufferSubData(GL_COPY_WRITE_BUFFER, 0, sizeof g_air, &g_air);
    told = g_air;
}

/* ------------------------------------------------------------------ the game's shaders */

static char *Put(char *to, const char *what, SIZE_T n)
{
    memcpy(to, what, n);
    to[n] = 0;
    return to + n;
}
#define PUT(to, what) to = Put(to, what, sizeof what - 1)

/* `what` stands at p, whatever its lines end with; how long it is there, 0 - it does not */
static SIZE_T Stands(const char *p, const char *what)
{
    const char *from = p;
    for (; *what; what++)
    {
        if (*what == '\n' && *p == '\r')
            p++;
        if (*p++ != *what)
            return 0;
    }
    return p - from;
}

char *AirShader(const char *text)
{
    /* the fog of all lit surfaces; what has only an opacity goes by a part of it; the black that is nothing but black */
    /* (what stands higher than the volume of the scattered light - 12.8 m of it hang down from the level's top - has the light of its uppermost layer: the tops of the towers were black by night) */
    static const char High[] = "vec3 vgi = vrPos.xyz * VXGIScl.xyz + VXGIPos;";
    static const char Lit[] = "b = min(distance(vrPos.xyz, ViewPos.xyz) * FogColr.w, 1.0);\ndiffuse.rgb = mix(diffuse.rgb, amb, b);", Part[] = "float b = 1.0 - min(distance(vrPos.xyz, ViewPos.xyz) * FogColr.w, 1.0);",
                      Black[] = "\nFragColor = MatEmi;";
    const char *main_ = strstr(text, "void main()"), *p;
    char *out, *to;
    SIZE_T n;
    int changed = 0;
    if (!main_ || !strstr(text, "in vec4 vrPos;") || strstr(text, "EckAir") || !*AirText())
        return NULL;
    if ((out = (char *)malloc(strlen(text) + strlen(AirText()) + 2000)) == NULL)
        return NULL;
    to = Put(out, text, main_ - text);
    to = Put(to, AirText(), strlen(AirText()));
    for (p = main_; *p;)
    {
        if (*p == 'v' && (n = Stands(p, High)) != 0)
        {
            to = Put(to, p, n);
            PUT(to, " if (eckEye.w > 0.5) vgi.y = min(vgi.y, 0.96);");
            p += n;
            continue;
        }
        if (*p == 'b' && !changed && (n = Stands(p, Lit)) != 0)
        {
            PUT(to, "if (eckEye.w > 0.5) diffuse.rgb = eckThrough(diffuse.rgb, vrPos.xyz); else {\n");
            to = Put(to, p, n);
            PUT(to, " }");
        }
        else if (*p == 'f' && !changed && (n = Stands(p, Part)) != 0)
        {
            to = Put(to, p, n);
            PUT(to, " if (eckEye.w > 0.5) b = sqrt(eckLeft(vrPos.xyz));");
        }
        else if ((*p == '\n' || *p == '\r') && !changed && (n = Stands(p, Black)) != 0)
        {
            to = Put(to, p, n);
            PUT(to, " if (eckEye.w > 0.5) FragColor.rgb = eckThrough(FragColor.rgb, vrPos.xyz);");
        }
        else
        {
            *to++ = *p++;
            *to = 0;
            continue;
        }
        p += n;
        changed = 1;
    }
    if (!changed)
    {
        free(out);
        return NULL;
    }
    return out;
}

void AirLinked(unsigned program)
{
    GLuint at;
    if (!Functions())
        return;
    at = pGetUniformBlockIndex(program, "EckAir");
    if (at != 0xFFFFFFFFu)
        pUniformBlockBinding(program, at, AIR_BINDING);
}

/* ------------------------------------------------------------------ the beginning of a picture */

/* right after the game has wiped it, it calls a function of its environment that does nothing: a return, and nothing behind it */
static const Site Places[] = {{"Background", 0x7CB90, 16, "C3 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00"}};
typedef void (*BackgroundFn)(BYTE *env, BYTE *lens);
static volatile BackgroundFn g_background;

static void OnBackground(BYTE *env, BYTE *lens)
{
    static int faults;
    if (faults > 4)
        return;
    __try
    {
        /* (the figure in the bag has a view and an environment of its own) */
        BYTE *camera = lens ? PTRAT(lens, 0x50) : NULL;
        int open = env && env[0x329], ours = open && CameraDraws(lens);
        AirFrame(open ? env : NULL, camera ? (const float *)(camera + 0x64) : NULL, ours);
        DeepFrame(lens);
        if (ours && !HideSolid())
            CameraFar(lens);
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        faults++;
        Log("air fault");
    }
}

int AirHooked(void) { return g_background != NULL; }

void AirStart(BYTE *image)
{
    if (PlacesRight(image, Places, 1, "air"))
        g_background = (BackgroundFn)Detour(0x7CB90, 5, (void *)OnBackground);
}
