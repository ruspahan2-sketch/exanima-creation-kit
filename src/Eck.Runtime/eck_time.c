/*
 * The pace of the game's time (0.9.58; in a file of its own since 0.9.65): the keys N and M of the kit's test copy, and an ability that slows everything
 * for a few seconds — «Адреналин», with the game's own picture of a heart that beats hard.
 *
 * The time of the game is the computer's less the sum of its pauses (0x4997E0): to go slower, a part of every frame is added to that sum, and all of it — the
 * steps of the worlds, what is drawn between them, fires, effects — goes slower together. One who has asked for nothing has nothing of it: the job stands in the
 * queue of the frames only while the time is slow.
 *
 * The sounds of the world go slower with it (0.9.68): longer and lower, as a film that is played slower. The game hands the pitch of every channel to the sound
 * library anew with every step of its mixer, by one function, and learns from the library when a sound has ended: so it is enough to stand in the way of that
 * function. The music, the sounds of the windows and the player's own heart go on as they are.
 *
 * The research: research/evidence/time_report.md.
 */
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include "eck_game.h"

#define TIME_LESS 0x4997E0      /* milliseconds the game stood: its time is the computer's less this (the sum of the pauses) */
#define TIME_NOW 0x4997D0       /* its time at this frame; +0x40 — since the last one, +0x30 — the last one's */
#define TIME_FRAME 0x4997F0     /* the frame in real milliseconds */
#define PAUSED 0x499860
#define HEART_ON 0x4F0630       /* the game's own picture of a heart that beats hard goes on */
#define HEART_CHANNEL 0x4F0670  /* where its sound is played; 0 — there was no place for it */

#define SET_NUMBER 0x4EE570     /* alSourcef, as the game has found it in the library */
#define SOURCES 0x4EED30        /* the library's sources: their names, how many there are, and which channel of the game each of them plays */
#define SOURCE_COUNT 0x4EED20
#define SOURCE_CHANNELS 0x4EED50
#define MIXER 0x4EEC90
#define MIXER_PLACE 0x80        /* the channel of the place's own hum */
#define CHANNEL_APART 0x4000    /* a mark of a channel: not a sound of the world (the windows, the music): it goes on in a pause too */
#define AL_PITCH 0x1003

static const Site Clock[] = {
    {"Clock", 0x2653B, 46, "89 05 7F 32 47 00 8B 15 99 32 47 00 29 D0 89 05 81 32 47 00 8B 15 AB 32 47 00 29 D0 89 05 B3 32 47 00 8B 05 6D 32 47 00 89 05 97 32 47 00"},
    {"ClockOfTheWorld", 0x8BDA0, 14, "E8 BB 61 F9 FF 2B 05 35 DA 40 00 89 45 B0"},
    {"Queue", 0x1A890, 24, "53 57 56 48 8D 64 24 E0 48 89 CB 48 89 D6 4C 89 C7 48 83 BB 08 08 00 00"},
};

/* how the game shows a bad wound of the player's character: with every beat of the heart the edges of the screen redden. It takes up to seven seconds of real time, or one
   more second from when it is told to end */
static const Site Heart[] = {
    {"HeartBegins", 0x13D700, 13, "48 8D 64 24 D8 83 3D 34 CE 17 00 01 7D"},
    {"HeartEnds", 0x13D7A0, 24, "80 3D 89 2E 3B 00 00 74 16 0F 1F 00 8B 05 0E C0 35 00 89 05 A8 2E 3B 00"},
};

/* the time does not jump from one pace to another: it slows down in so many real milliseconds, and comes back in so many */
#define EASE_IN 250.0
#define EASE_OUT 700.0

static volatile LONG g_keys = 1000;                 /* thousandths of the usual pace: what the keys have set */
static volatile LONG g_slow = 1000, g_slow_ms;      /* what an ability has asked for, for how long (real time while the game goes) */
static volatile LONG g_slow_new, g_pacing;          /* it has just asked; the job below is in the queue */
static volatile LONG g_heart;                       /* the heart is to beat meanwhile */
static double g_owed, g_passed;

static const Site Sounds[] = {
    {"PitchBegins", 0xCDDB1, 41, "F3 41 0F 10 54 24 14 F3 0F 59 15 30 5F 1E 00 BA 03 10 00 00 48 8B 0D 64 0F 42 00 41 8B 44 24 08 8B 0C 81 FF 15 96 07 42 00"},
    {"PitchGoes", 0xCE067, 37, "F3 0F 10 56 14 F3 0F 59 15 7C 5C 1E 00 BA 03 10 00 00 48 8B 0D B0 0C 42 00 8B 46 08 8B 0C 81 FF 15 E4 04 42 00"},
};

typedef void (*NumberFn)(DWORD source, int what, float value);
static NumberFn g_number;               /* the library's own */
static volatile float g_sound = 1;      /* how fast the sounds of the world go */

/* whether what this source plays belongs to the world */
static int OfTheWorld(DWORD source)
{
    const DWORD *names = (const DWORD *)PTRAT(GAME(SOURCES), 0);
    BYTE **channels = (BYTE **)PTRAT(GAME(SOURCE_CHANNELS), 0), *mixer = PTRAT(GAME(MIXER), 0);
    int i, n = *(volatile int *)GAME(SOURCE_COUNT);
    for (i = 0; names && channels && i < n; i++)
        if (names[i] == source)
        {
            BYTE *channel = channels[i];
            if (!channel || channel == PTRAT(GAME(HEART_CHANNEL), 0))
                return 0;
            return !(*(volatile DWORD *)channel & CHANNEL_APART) || (mixer && channel == PTRAT(mixer, MIXER_PLACE));
        }
    return 0;
}

static void SetNumber(DWORD source, int what, float value)
{
    float pace = g_sound;
    if (what == AL_PITCH && pace < 1 && OfTheWorld(source))
        value *= pace;
    g_number(source, what, value);
}

/* once, when the time is to go slower for the first time */
static void SoundsReady(void)
{
    static LONG asked;
    HMODULE library;
    if (InterlockedExchange(&asked, 1) || !PlacesRight(g_image, Sounds, sizeof Sounds / sizeof Sounds[0], "sounds"))
        return;
    library = GetModuleHandleA("OpenAL64.dll");
    g_number = library ? (NumberFn)GetProcAddress(library, "alSourcef") : NULL;
    /* (a game without sound has no library, and somebody else's function there is left alone) */
    if (!g_number || PTRAT(GAME(SET_NUMBER), 0) != (BYTE *)g_number)
    {
        Log("sounds keep their pace");
        return;
    }
    InterlockedExchangePointer((void **)GAME(SET_NUMBER), (void *)SetNumber);
    Log("sounds go with the time");
}

static void Beat(double left)
{
    static int told;
    static LONG there;      /* 0 — not asked yet, 1 — the places are right, 2 — not */
    if (!there)
        there = PlacesRight(g_image, Heart, sizeof Heart / sizeof Heart[0], "heart") ? 1 : 2;
    if (!g_heart || there != 1)
        return;
    if (left > 1000)
    {
        told = 0;
        /* (it ends by itself after seven seconds: for a longer time — anew) */
        if (!*GAME(HEART_ON) && PTRAT(GAME(PLAYER), 0))
            ((void (*)(void))GAME(0x13D700))();
    }
    else if (!told)
    {
        told = 1;
        g_heart = 0;
        /* (without a channel the game would write its loudness nowhere) */
        if (*GAME(HEART_ON) && PTRAT(GAME(HEART_CHANNEL), 0))
            ((void (*)(void))GAME(0x13D7A0))();
    }
}

static double Slowed(double frame)
{
    double k, in, out, left;
    LONG ms;
    if (InterlockedExchange(&g_slow_new, 0))
        /* one more of them while the time is slow already: from here on, without coming back to the usual pace between */
        g_passed = g_passed > 0 ? EASE_IN : 0;
    ms = g_slow_ms;
    g_passed += frame;
    left = ms - g_passed;
    /* (in the main menu there is nobody to be quick) */
    if (left > 0 && !PTRAT(GAME(PLAYER), 0))
        left = 0;
    Beat(left);
    if (left <= 0)
    {
        /* (not over one that has been asked for this very moment) */
        InterlockedCompareExchange(&g_slow_ms, 0, ms);
        g_passed = 0;
        return 1;
    }
    in = g_passed / EASE_IN;
    out = left / EASE_OUT;
    k = in < out ? in : out;
    k = k > 1 ? 1 : k < 0 ? 0 : k;
    /* the number of times goes evenly, not the pace: the ear and the eye take it so */
    return 1 / (1 + (1000.0 / g_slow - 1) * k);
}

static void Begin(void);

/* once a frame, right after the game has taken its time for it and before anything uses it */
static char Pace(void *data)
{
    double pace = g_keys / 1000.0;
    if (*(volatile int *)GAME(PAUSED) < 1)
    {
        double frame = *(volatile DWORD *)GAME(TIME_FRAME), slow = 1;
        DWORD less;
        if (g_slow_ms > 0)
            slow = Slowed(frame > 200 ? 200 : frame);
        if (slow < pace)
            pace = slow;
        g_owed += frame * (1 - pace);
        g_sound = (float)pace;
        less = (DWORD)g_owed;
        g_owed -= less;
        *(volatile DWORD *)GAME(TIME_LESS) += less;
        *(volatile DWORD *)GAME(TIME_NOW) -= less;
        *(volatile DWORD *)GAME(TIME_NOW + 0x40) -= less;
        *(volatile DWORD *)GAME(TIME_NOW + 0x30) = *(volatile DWORD *)GAME(TIME_NOW);
    }
    if (g_keys >= 1000 && g_slow_ms <= 0)
    {
        g_sound = 1;
        InterlockedExchange(&g_pacing, 0);
        /* somebody may have asked between the two lines above: his word found the job "in the queue" */
        if (g_keys < 1000 || g_slow_ms > 0)
            Begin();
        return 0;
    }
    ((QueueFn)GAME(0x1A890))(GAME(MAIN_QUEUE), Pace, data);
    return 0;
}

int TimeReady(void)
{
    static LONG ready;      /* 0 — not asked yet, 1 — yes, 2 — no */
    if (!ready)
        ready = PlacesRight(g_image, Clock, sizeof Clock / sizeof Clock[0], "time") ? 1 : 2;
    return ready == 1;
}

static void Begin(void)
{
    if (!InterlockedExchange(&g_pacing, 1))
    {
        SoundsReady();
        g_owed = 0;
        ((QueueFn)GAME(0x1A890))(GAME(MAIN_QUEUE), Pace, NULL);
    }
}

static volatile LONG g_told;            /* the keys' pace is another player's */

static void Keys(int thousandths, int told)
{
    InterlockedExchange(&g_keys, thousandths);
    InterlockedExchange(&g_told, told && thousandths < 1000);
    Log("pace %d%s", thousandths, told ? " by another" : "");
    if (thousandths < 1000)
        Begin();
}

static void Slow(LONG thousandths, LONG ms, int heart, int told)
{
    InterlockedExchange(&g_heart, heart);
    InterlockedExchange(&g_slow, thousandths);
    InterlockedExchange(&g_slow_ms, ms);
    InterlockedExchange(&g_slow_new, 1);
    Log("time slower %.1f for %.1f s%s", 1000.0 / thousandths, ms / 1000.0, told ? " by another" : "");
    Begin();
}

/* the keys: so many thousandths of the usual pace, till they set another. (Who play together have one time: two worlds that go at two paces come apart) */
void TimeKeys(int thousandths)
{
    if (!TimeReady())
        return;
    Keys(thousandths, 0);
    NetTime(thousandths, 0, 0);
}

/* an ability: so many times slower for so many seconds of the player's own time, with the beating heart or without; the last one asked for counts */
void TimeSlow(float times, float seconds, int heart)
{
    LONG slow, ms;
    if (!TimeReady() || !(times > 1) || !(seconds > 0))
        return;
    slow = (LONG)(1000 / (times > 20 ? 20 : times));
    ms = (LONG)((seconds > 120 ? 120 : seconds) * 1000);
    Slow(slow, ms, heart, 0);
    NetTime(0, slow, ms);
}

void TimeTold(int keys, int slow, int ms)
{
    if (!TimeReady())
        return;
    if (ms > 0)
    {
        if (ms <= 120000 && slow >= 50 && slow < 1000)
            Slow(slow, ms, 0, 1);
    }
    else if (keys >= 0 && keys <= 1000)
    {
        Keys(keys, 1);
        PaceTold(keys);
    }
}

int TimePace(void) { return g_keys; }

void TimeAlone(void)
{
    if (!g_told)
        return;
    Keys(1000, 1);
    PaceTold(1000);
}
