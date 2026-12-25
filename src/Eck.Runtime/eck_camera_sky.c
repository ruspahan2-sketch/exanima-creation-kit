/*
 * The sky behind everything, for the views from behind and out of the eyes (0.9.72, the user's point 64): the game's own camera looks down and never sees one, so where nothing stands it draws black.
 *
 * In a level with a sky (the open arenas, or one the kit has put a sky over: eck_sky.c) this lays a picture of it under the scene, made of the numbers the game lights the level with at that moment: the
 * colours of the fog at the edge of the earth, darker and bluer upwards, the sun or the moon where its light comes from, stars by night, clouds that go with the wind. It is the picture the editor's free
 * camera shows, by one text (Sky.glsl): its edge goes into the haze, and where a sea goes on past the rim of the level it goes on to that edge.
 *
 * The place for it is the game's own: when all that is solid has been drawn it calls a function of its environment that does nothing (FUN_10007cb70, eck_hide.c; till 0.9.77 the one it calls when it has wiped the
 * picture, FUN_10007cb90: most of the sky was reckoned to be covered by walls). It draws four pictures side by side at once, each a part
 * of a pixel beside the others, and lays them over one another later: the sky goes into each. Every switch of OpenGL that is touched is put back: the game remembers what it has set and does not ask.
 */
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <gl/GL.h>
#include <math.h>
#include <string.h>
#include "eck_camera.h"
#include "eck_fast.h"
#include "eck_air.h"

#define PICTURES 0x49ACB0       /* how many it draws side by side, less one */
#define PICTURE_AT 0x49ACD0     /* the place of each: x, y, width, height */
#define PICTURE_LENS 0x49AD10   /* its projection */

typedef char GLchar;
#define GL_FRAGMENT_SHADER 0x8B30
#define GL_VERTEX_SHADER 0x8B31
#define GL_COMPILE_STATUS 0x8B81
#define GL_LINK_STATUS 0x8B82
#define GL_CURRENT_PROGRAM 0x8B8D
#define GL_VERTEX_ARRAY_BINDING 0x85B5

#define NEW(F) \
    F(GLuint, CreateShader, (GLenum)) F(void, ShaderSource, (GLuint, GLsizei, const GLchar *const *, const GLint *)) F(void, CompileShader, (GLuint)) F(void, GetShaderiv, (GLuint, GLenum, GLint *)) \
    F(void, GetShaderInfoLog, (GLuint, GLsizei, GLsizei *, GLchar *)) F(GLuint, CreateProgram, (void)) F(void, AttachShader, (GLuint, GLuint)) F(void, LinkProgram, (GLuint)) F(void, GetProgramiv, (GLuint, GLenum, GLint *)) \
    F(void, UseProgram, (GLuint)) F(GLint, GetUniformLocation, (GLuint, const GLchar *)) F(void, Uniform1f, (GLint, GLfloat)) F(void, Uniform2f, (GLint, GLfloat, GLfloat)) F(void, Uniform3f, (GLint, GLfloat, GLfloat, GLfloat)) \
    F(void, Uniform4f, (GLint, GLfloat, GLfloat, GLfloat, GLfloat)) F(void, Uniform3fv, (GLint, GLsizei, const GLfloat *)) F(void, GenVertexArrays, (GLsizei, GLuint *)) F(void, BindVertexArray, (GLuint)) \
    F(void, DeleteShader, (GLuint))
/* (out of the library the game has loaded itself: the module is not bound to it) */
#define OLD(F) \
    F(void, Enable, (GLenum)) F(void, Disable, (GLenum)) F(GLboolean, IsEnabled, (GLenum)) F(void, GetIntegerv, (GLenum, GLint *)) F(void, GetBooleanv, (GLenum, GLboolean *)) F(void, DepthMask, (GLboolean)) F(void, DepthFunc, (GLenum)) \
    F(void, Viewport, (GLint, GLint, GLsizei, GLsizei)) F(void, DrawArrays, (GLenum, GLint, GLsizei))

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

static const char Vertex[] = "#version 150\nvoid main() { gl_Position = vec4(vec2(float((gl_VertexID << 1) & 2), float(gl_VertexID & 2)) * 2.0 - 1.0, 1.0, 1.0); }\n";

static const char Fragment[] =
    "out vec4 oColor;\n"
    "uniform vec4 uAt, uLens;\n"                /* the picture's place, pixels; what the projection makes of a direction */
    "uniform vec3 uAxes[3];\n"                  /* to the right, up, back */
    "void main() {\n"
    "    vec2 on = (gl_FragCoord.xy - uAt.xy) / uAt.zw * 2.0 - 1.0;\n"
    "    vec3 d = normalize(uAxes[0] * ((on.x + uLens.z) * uLens.x) + uAxes[1] * ((on.y + uLens.w) * uLens.y) - uAxes[2]);\n"
    "    oColor = vec4(clamp(eckBehindAll(d), 0.0, 1.0), 1.0);\n"
    "}\n";

static GLuint g_program, g_empty;
static GLint g_at, g_lens, g_axes;

static GLuint Shader(GLenum kind, const char *text)
{
    GLuint s = pCreateShader(kind);
    GLint right = 0;
    char words[300];
    const char *parts[4] = {"#version 150\n", AirText(), SkyText(), text};
    if (kind == GL_VERTEX_SHADER)
        pShaderSource(s, 1, &text, NULL);
    else
        pShaderSource(s, 4, parts, NULL);
    pCompileShader(s);
    pGetShaderiv(s, GL_COMPILE_STATUS, &right);
    if (!right)
    {
        words[0] = 0;
        pGetShaderInfoLog(s, sizeof words - 1, NULL, words);
        words[sizeof words - 1] = 0;
        Log("camera sky shader %s", words);
        return 0;
    }
    return s;
}

static int Ready(void)
{
    static int tried;
    GLuint v, f;
    GLint right = 0;
    if (tried)
        return g_program != 0;
    tried = 1;
    if (!Functions())
    {
        Log("camera sky off opengl=old");
        return 0;
    }
    v = Shader(GL_VERTEX_SHADER, Vertex);
    f = Shader(GL_FRAGMENT_SHADER, Fragment);
    if (!v || !f)
        return 0;
    g_program = pCreateProgram();
    pAttachShader(g_program, v);
    pAttachShader(g_program, f);
    pLinkProgram(g_program);
    pGetProgramiv(g_program, GL_LINK_STATUS, &right);
    pDeleteShader(v);
    pDeleteShader(f);
    if (!right)
    {
        Log("camera sky off program=not-linked");
        g_program = 0;
        return 0;
    }
    pGenVertexArrays(1, &g_empty);
#define PLACE(to, name) to = pGetUniformLocation(g_program, name)
    PLACE(g_at, "uAt"), PLACE(g_lens, "uLens"), PLACE(g_axes, "uAxes");
    AirLinked(g_program);
    return 1;
}

static void Switch(GLenum what, GLboolean on) { (on ? pEnable : pDisable)(what); }

void CameraSky(const float axes[9])
{
    static const GLenum Switches[] = {GL_DEPTH_TEST, GL_BLEND, GL_CULL_FACE, GL_SCISSOR_TEST, GL_POLYGON_OFFSET_FILL};
    GLboolean had[5], depth = 1;
    GLint program = 0, array = 0, place[4] = {0}, func = GL_LEQUAL;
    int i, n = *(int *)GAME(PICTURES);
    if (!AirNow()->on || !Ready())
        return;
    for (i = 0; i < 5; i++)
        had[i] = pIsEnabled(Switches[i]);
    pGetBooleanv(GL_DEPTH_WRITEMASK, &depth);
    pGetIntegerv(GL_CURRENT_PROGRAM, &program);
    pGetIntegerv(GL_VERTEX_ARRAY_BINDING, &array);
    pGetIntegerv(GL_VIEWPORT, place);

    for (i = 1; i < 5; i++)
        pDisable(Switches[i]);
    /* (at the farthest there is: only where nothing stands) */
    pGetIntegerv(GL_DEPTH_FUNC, &func);
    pEnable(GL_DEPTH_TEST);
    pDepthFunc(GL_LEQUAL);
    pDepthMask(0);
    pUseProgram(g_program);
    pBindVertexArray(g_empty);
    pUniform3fv(g_axes, 3, axes);
    for (i = 0; i <= n && i < 4; i++)
    {
        const int *at = (const int *)GAME(PICTURE_AT) + i * 4;
        const float *lens = (const float *)GAME(PICTURE_LENS) + i * 16;
        if (at[2] <= 0 || at[3] <= 0 || !(fabsf(lens[0]) > 1e-4f) || !(fabsf(lens[5]) > 1e-4f))
            continue;
        pViewport(at[0], at[1], at[2], at[3]);
        pUniform4f(g_at, (float)at[0], (float)at[1], (float)at[2], (float)at[3]);
        pUniform4f(g_lens, 1 / lens[0], 1 / lens[5], lens[8], lens[9]);
        pDrawArrays(GL_TRIANGLES, 0, 3);
    }

    pBindVertexArray((GLuint)array);
    pUseProgram((GLuint)program);
    pViewport(place[0], place[1], place[2], place[3]);
    FastAfter();
    pDepthMask(depth);
    pDepthFunc((GLenum)func);
    for (i = 0; i < 5; i++)
        Switch(Switches[i], had[i]);
}
