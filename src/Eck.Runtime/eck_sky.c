/*
 * The sky and the weather of a level (0.9.69, the user's point 53): the sun and the moon with their shadows, the light of the sky, clouds, fog, rain with thunder, wind, days that go by.
 *
 * All of it is the game's own, made for its open arenas (FUN_10017d1c0 sets it up there from a dice); a level of the story has none. The kit says in eck_sky.txt which level has what, the
 * module sets the numbers of the game's environment (scene+0x1C08) by the game's functions when such a level has begun. Events and abilities change them later, slowly or at once.
 *
 * The game does the rest by itself, each frame: how rain begins and ends in ten seconds and wets the ground, when it thunders, how the day goes on (+0x248).
 *
 * The research: research/evidence/sky_report.md.
 */
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include "eck_net.h"
#include "eck_sky.h"

#define ENVIRONMENT 0x1C08      /* of a scene */
#define SCENE_SOUND 0x1DF0      /* the mixer of a scene: whether it echoes */
#define MIXER 0x4EEC90
#define ARENA_TINT 0x2BB540     /* what FUN_10017d1c0 gives the tint */
#define MAIN_SCENE 0x4F0BD0     /* the scene FUN_10017d5d0 takes the sky away from */
#define TIME_NOW 0x4997D0

/* of the environment */
#define FOG_ON 0x20
#define FOG_FAR 0x58            /* the fog hides all at this² × +0x318 + 100 */
#define FOG_SCALE 0x318
#define SUNLIGHT 0xF8           /* the light of the sun or the moon */
#define SIDE 0x104              /* where the day goes over the level: -1 … 1, half turns */
#define TIME 0x108              /* the part of the day: 0 midnight, 0.5 noon */
#define DAYLIGHT 0x10C          /* what FUN_10007b4f0 makes of it: above 0.5 the sun is up */
#define WIND 0x110
#define CLOUDS 0x22C            /* 0.2 … 2.6 */
#define WET 0x230               /* how wet all is by now; goes to +0x234 by a tenth in a second */
#define RAIN 0x234
#define DAY_CLOCK 0x244
#define DAY_SPEED 0x248         /* parts of the day in a second */
#define SKY_ON 0x329

static const Site Places[] = {
    {"Sunlight", 0x7CBA0, 24, "53 48 8D 64 24 E0 48 89 CB 89 93 00 01 00 00 85 D2 74 3D 83 EA 01 74 08"},
    {"SkyOn", 0x7CC30, 24, "53 56 48 8D 64 24 D8 48 89 CB 3A 93 29 03 00 00 0F 84 64 01 00 00 66 90"},
    {"FogFar", 0x7BBD0, 24, "48 89 C8 F3 0F 10 40 58 F3 0F 59 C0 F3 0F 59 80 18 03 00 00 F3 0F 58 05"},
    {"Tint", 0x7B4A0, 24, "48 8D 64 24 C8 48 89 C8 48 8B 0A 48 89 4C 24 20 48 8B 52 08 48 89 54 24"},
    {"RainTo", 0x7C1C0, 24, "53 48 8D 64 24 D0 66 0F 7F 74 24 20 48 89 CB 0F 28 F1 0F 2F 35 FF 56 28"},
    {"RainOff", 0x7C500, 24, "53 48 8D 64 24 E0 48 89 CB 8B 05 C9 53 28 00 89 83 34 02 00 00 8B 05 BD"},
    {"TimeOfDay", 0x7B4F0, 24, "53 48 8D 64 24 90 66 0F 7F 74 24 50 66 44 0F 7F 44 24 60 48 89 CB 44 0F"},
    {"Echo", 0xCDAE0, 24, "53 48 8D 64 24 E0 48 89 CB 3A 93 94 00 00 00 0F 84 A7 00 00 00 0F 1F 00"},
    {"Ambience", 0xCE830, 24, "55 48 89 E5 48 8D A4 24 50 FF FF FF 48 89 5D 88 48 89 7D 90 48 89 75 98"},
    {"AmbienceOff", 0xCE7B0, 24, "53 48 8D 64 24 E0 48 89 CB 48 83 BB 80 00 00 00 00 74 0D 48 8D 8B 80 00"},
    {"Indoors", 0x17D5D0, 24, "53 48 8D 64 24 E0 48 83 3D F2 35 37 00 00 75 08 E8 6B 3C 00 00 0F 1F 00"},
};

typedef void (*SwitchFn)(BYTE *env, int on);
typedef void (*SkyFn)(BYTE *env, char on, __int64 zero);
typedef void (*PlainFn)(BYTE *env);
typedef void (*NumberFn)(BYTE *env, float number);
typedef void (*TimeFn)(BYTE *env, float side, float time);
typedef void (*AmbienceFn)(BYTE *mixer, const char *name, float loud);

#define MOST 64
static struct { DWORD locale; Sky sky; } g_skies[MOST];
static int g_count;
static volatile LONG g_level;           /* the level that has begun, by the thread of its steps; 0 — none */
static CRITICAL_SECTION g_lock;

/* the main thread's: what is over the level now, and where it goes to */
static struct { LONG level; int on, nature; BYTE *scene; Sky now, from, to; DWORD since, over, told; } g_state;
static struct { int wanted; Sky to; int what; DWORD over; int told; } g_change;

static BYTE *EnvOf(BYTE *scene) { return scene ? PTRAT(scene, ENVIRONMENT) : NULL; }
static float Bound(float v, float lo, float hi) { return v < lo ? lo : v > hi ? hi : v; }

/* birds by day, crickets by night, wind when it is strong; in rain the rain is heard */
static void Nature(BYTE *env, int anew)
{
    static char *day, *night, *wind;
    BYTE *mixer = PTRAT(GAME(MIXER), 0);
    float blows = F32AT(env, WIND);
    int what = !g_state.now.open ? 0 : F32AT(env, RAIN) > 0.01f ? 1 : F32AT(env, DAYLIGHT) < 0.5f ? 2 : blows > 0.75f ? 3 : 4;
    if (!mixer || (what == g_state.nature && !anew))
        return;
    g_state.nature = what;
    if (!day)
    {
        day = GameString("NtrA", 4);
        night = GameString("NtrAN", 5);
        wind = GameString("NtrW", 4);
    }
    if (what == 1)
        ((PlainFn)GAME(0xCE7B0))(mixer);
    else if (what)
        ((AmbienceFn)GAME(0xCE830))(mixer, what == 2 ? night : what == 3 ? wind : day, what == 2 ? 0.3f : 1);
}

/* the numbers of the environment: what is, not where it goes to */
static void Set(BYTE *env, const Sky *s, int at_once)
{
    float rain = s->rain;
    F32AT(env, FOG_FAR) = sqrtf(Bound(s->fog, 3, 1000) / 1000);     /* metres, by a scale of 100000 cm */
    ((PlainFn)GAME(0x7BBD0))(env);
    F32AT(env, WIND) = s->wind;
    F32AT(env, CLOUDS) = 0.2f + 2.4f * s->clouds;
    if (fabsf(rain - F32AT(env, RAIN)) > 0.02f || (rain <= 0.01f) != (F32AT(env, RAIN) <= 0.01f))
        ((NumberFn)GAME(0x7C1C0))(env, rain);
    if (at_once)
        F32AT(env, WET) = max(0, F32AT(env, RAIN) - 0.01f);
    ((TimeFn)GAME(0x7B4F0))(env, s->side, s->time);
}

static void Open(BYTE *scene, const Sky *s)
{
    BYTE *env = EnvOf(scene), *sound = PTRAT(scene, SCENE_SOUND), *light;
    if (s->open && sound)
        ((void (*)(BYTE *, int))GAME(0xCDAE0))(sound, 0);
    U32AT(env, FOG_ON) = 1;
    F32AT(env, FOG_SCALE) = 100000;
    ((void (*)(BYTE *, BYTE *))GAME(0x7B4A0))(env, GAME(ARENA_TINT));
    ((SwitchFn)GAME(0x7CBA0))(env, 2);
    ((SkyFn)GAME(0x7CC30))(env, 1, 0);
    U32AT(env, DAY_CLOCK) = U32AT(GAME(TIME_NOW), 0);
    F32AT(env, DAY_SPEED) = s->day > 0 ? 1 / Bound(s->day, 10, 1e6f) : 0;
    Set(env, s, 1);
    light = PTRAT(env, SUNLIGHT);
    if (light)
        U32AT(light, 0xE4) = 0;
    g_state.on = 1;
    g_state.scene = scene;
    g_state.now = g_state.from = g_state.to = *s;
    g_state.over = 0;
    Nature(env, 1);
    Log("sky time=%.3f side=%.2f clouds=%.2f fog=%.0f rain=%.2f wind=%.2f day=%.0f open=%d", s->time, s->side, s->clouds, s->fog, s->rain, s->wind, s->day, s->open);
}

/* under the roof again, as the game leaves its open arenas */
static int Shut(void)
{
    BYTE *scene = PTRAT(GAME(MAIN_SCENE), 0), *env = EnvOf(scene);
    if (!env || !*(env + SKY_ON))
        return 1;
    /* (the light of the sun leaves the scene: not while others go through it) */
    if (!LeavesNow())
        return 0;
    F32AT(env, DAY_SPEED) = 0;
    ((void (*)(void))GAME(0x17D5D0))();
    Log("sky none");
    return 1;
}

static float Way(float a, float b, float u) { return a + (b - a) * u; }

/* what an event, an ability or another player's game has asked for */
static void Changes(BYTE *env, DWORD now)
{
    Sky *s = &g_state.now;
    float u;
    int wanted, what = 0, told = 0;
    Sky to = *s;
    DWORD over = 0;
    EnterCriticalSection(&g_lock);
    wanted = g_change.wanted;
    if (wanted)
    {
        to = g_change.to;
        what = g_change.what;
        over = g_change.over;
        told = g_change.told;
        g_change.wanted = 0;
    }
    LeaveCriticalSection(&g_lock);
    /* (the game's own clock moves the day) */
    s->time = F32AT(env, TIME);
    if (wanted)
    {
        g_state.from = *s;
        if (!(what & SKY_TIME))
            to.time = s->time;
        if (!(what & SKY_WEATHER))
        {
            to.clouds = g_state.to.clouds;
            to.fog = g_state.to.fog;
            to.rain = g_state.to.rain;
            to.wind = g_state.to.wind;
        }
        to.side = s->side;
        to.day = s->day;
        to.open = s->open;
        g_state.to = to;
        g_state.since = now;
        g_state.over = max(over, 1);
        g_state.told = what;
        if (!told || what != SKY_TIME || over)
            Log("sky goes to time=%.3f clouds=%.2f fog=%.0f rain=%.2f wind=%.2f in %.1f s%s", to.time, to.clouds, to.fog, to.rain, to.wind, over / 1000.0, told ? " by another" : "");
        if (!told)
            NetSky(-1, &to, what, over);
    }
    if (!g_state.over)
        return;
    u = min(1.0f, (now - g_state.since) / (float)g_state.over);
    if (g_state.told & SKY_TIME)
    {
        /* forward, over midnight too: a day does not go back */
        float far_ = g_state.to.time - g_state.from.time;
        far_ -= floorf(far_);
        s->time = g_state.from.time + far_ * u;
        s->time -= floorf(s->time);
    }
    s->clouds = Way(g_state.from.clouds, g_state.to.clouds, u);
    /* (how far one sees goes by steps of so many times, not of so many metres) */
    s->fog = g_state.from.fog * powf(g_state.to.fog / g_state.from.fog, u);
    s->wind = Way(g_state.from.wind, g_state.to.wind, u);
    s->rain = g_state.to.rain;          /* the game lets it begin and end in ten seconds of its own */
    Set(env, s, 0);
    if (u >= 1)
        g_state.over = 0;
}

/* once a frame, while there is a level with a sky in the file */
static char Frame(void *data)
{
    __try
    {
        BYTE *player = PTRAT(GAME(PLAYER), 0), *scene = player ? SceneOf(player) : NULL, *env = EnvOf(scene);
        LONG level = scene && *(volatile DWORD *)GAME(IN_LEVEL) ? g_level : 0;
        DWORD now = U32AT(GAME(TIME_NOW), 0);
        if (level != g_state.level || (g_state.on && !level))
        {
            if (!g_state.on || Shut())
            {
                int i;
                g_state.on = 0;
                g_state.level = level;
                EnterCriticalSection(&g_lock);
                g_change.wanted = 0;
                LeaveCriticalSection(&g_lock);
                for (i = 0; level && env && i < g_count; i++)
                    if (g_skies[i].locale == *(DWORD *)GAME(LOCALE))
                    {
                        Open(scene, &g_skies[i].sky);
                        break;
                    }
            }
        }
        else if (g_state.on && env)
        {
            static DWORD said;
            Changes(env, now);
            Nature(env, 0);
            /* who plays with others: the day goes on in every copy by itself, now and then it is made the same */
            if (g_state.now.day > 0 && now - said > 15000)
            {
                said = now;
                if (!NetGuest())
                    NetSky(-1, &g_state.now, SKY_TIME, 0);
            }
        }
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("sky fault");
        return 0;
    }
    ((QueueFn)GAME(0x1A890))(GAME(MAIN_QUEUE), Frame, data);
    return 0;
}

/* before each step of the world: which level he is in is counted there */
static char Step(void *data)
{
    BYTE *player = PTRAT(GAME(PLAYER), 0), *scene = player ? SceneOf(player) : NULL;
    InterlockedExchange(&g_level, (LONG)LevelNow(scene));
    ((QueueFn)GAME(0x1A890))(GAME(SIM_QUEUE), Step, data);
    return 0;
}

/* any thread: what — SKY_TIME, SKY_WEATHER or both; in a level without a sky nothing happens */
void SkyTo(const Sky *to, int what, float seconds, int told)
{
    if (!g_count)
        return;
    EnterCriticalSection(&g_lock);
    if (g_change.wanted)
    {
        /* one more before the frame has taken the first: both */
        Sky was = g_change.to;
        g_change.to = *to;
        if (!(what & SKY_TIME))
            g_change.to.time = was.time;
        if (!(what & SKY_WEATHER))
        {
            float time = to->time;
            g_change.to = was;
            g_change.to.time = time;
        }
        what |= g_change.what;
    }
    else
        g_change.to = *to;
    g_change.what = what;
    g_change.over = (DWORD)(Bound(seconds, 0, 3600) * 1000);
    g_change.told = told;
    g_change.wanted = 1;
    LeaveCriticalSection(&g_lock);
}

/* 1 — there is a sky over the level now; what it is */
int SkyNow(Sky *now)
{
    if (!g_state.on)
        return 0;
    *now = g_state.now;
    return 1;
}

static int Load(const wchar_t *dir)
{
    wchar_t path[MAX_PATH];
    char line[256];
    FILE *f;
    _snwprintf_s(path, MAX_PATH, _TRUNCATE, L"%s\\eck_sky.txt", dir);
    if (_wfopen_s(&f, path, L"rb") || !f)
        return 0;
    if (!fgets(line, sizeof line, f) || strncmp(line, "eck-sky 1", 9))
    {
        Log("sky off file=not-ours-or-newer");
        fclose(f);
        return 0;
    }
    while (g_count < MOST && fgets(line, sizeof line, f))
    {
        Sky s;
        DWORD locale;
        if (sscanf_s(line, "sky %lu %f %f %f %f %f %f %f %d", &locale, &s.time, &s.side, &s.clouds, &s.fog, &s.rain, &s.wind, &s.day, &s.open) != 9)
            continue;
        s.time = Bound(s.time, 0, 1);
        s.side = Bound(s.side, -1, 1);
        s.clouds = Bound(s.clouds, 0, 1);
        s.fog = Bound(s.fog, 3, 1000);
        s.rain = Bound(s.rain, 0, 1);
        s.wind = Bound(s.wind, 0, 1);
        g_skies[g_count].locale = locale;
        g_skies[g_count++].sky = s;
    }
    fclose(f);
    return g_count;
}

/* called once from the module's thread */
void SkyStart(BYTE *image, const wchar_t *dir)
{
    if (!Load(dir))
        return;
    if (!PlacesRight(image, Places, sizeof Places / sizeof Places[0], "sky") || !QueuesReady())
    {
        g_count = 0;
        return;
    }
    InitializeCriticalSection(&g_lock);
    Log("sky on levels=%d", g_count);
    ((QueueFn)GAME(0x1A890))(GAME(SIM_QUEUE), Step, NULL);
    ((QueueFn)GAME(0x1A890))(GAME(MAIN_QUEUE), Frame, NULL);
}
