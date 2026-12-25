/*
 * The body of the player's character (0.9.64): the bag laid out anew with a square that shows what his body is, how it grows — by fights and moving,
 * by food and drink — and what a body can do: health, strength, quickness, how much it carries and pulls.
 *
 * Nothing here happens without the file eck_body.txt next to the exe, and nothing on another build: the places are compared first.
 *
 * What the body is stands where the game itself has it: two numbers of the character's record (+0x2C fat, +0x30 softness), which the game keeps in its
 * saves and builds the look by; the window where a character is made sets them, after it nothing of the game's does. Here they are read as two others:
 * the muscles, m = 1 − softness, and the fat f above what muscles alone weigh: fat of the record = m/2 + f · (1 − m/2). So the four corners of the
 * square are four bodies: frail (0, 0), fat (1, 0), strong (0, 1), large (1, 1). One who was made leaner than his muscles (the game's «wiry») has f below 0,
 * down to −1: fat of the record = m/2 · (1 + f); he can what one without fat can.
 *
 * The threads: the window, the look and the mouse belong to the main one; the growth, the numbers and the joints of the body — to the thread of the
 * world's steps.
 *
 * The research: research/evidence/body_report.md.
 */
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <math.h>
#include <stdarg.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include "eck_game.h"
#include "eck_water.h"

static const Site Places[] = {
    {"FigureReady", 0x139810, 24, "53 56 48 8D 64 24 D8 48 89 CB 48 89 D6 48 89 D9 B2 01 E8 49 FC EE FF 48"},
    {"FigureCall", 0x139C76, 5, "E8 95 FB FF FF"},
    {"FigureCallLater", 0x139A3A, 5, "E8 D1 FD FF FF"},
    {"Layout", 0x2BCC0, 24, "53 48 8D 64 24 E0 48 89 CB 8B 43 5C 83 E0 30 76 0F 48 8B 83 30 01 00 00"},
    {"Rows", 0x2B200, 24, "53 57 56 41 54 48 8D 64 24 D8 48 89 CB 48 89 D6 44 89 C7 45 88 CC 80 BB"},
    {"Picker", 0x292A20, 24, "55 48 89 E5 48 8D 64 24 C0 48 89 4D E8 48 89 55 F0 4C 89 45 F8 48 83 7D"},
    {"PickerPaint", 0x292AF0, 24, "53 48 8D 64 24 C0 66 0F 7F 74 24 20 66 44 0F 7F 44 24 30 48 89 CB 48 63"},
    {"PickerPressed", 0x292BE0, 24, "53 57 56 48 8D 64 24 E0 48 89 CB 48 89 D6 41 81 E0 FF FF 00 00 48 89 F2"},
    {"Released", 0x2DF60, 24, "53 57 56 48 8D 64 24 D0 48 89 CB 66 44 89 C6 8B 42 18 89 44 24 20 8B 42"},
    {"Pressed", 0x2DBC0, 24, "53 57 56 41 54 41 55 48 8D 64 24 D0 48 89 CB 48 89 D6 44 89 C7 81 E7 FF"},
    {"BoxMouse", 0x10EC70, 24, "53 57 56 41 54 41 55 41 56 41 57 48 8D 64 24 E0 49 89 CE 48 89 D6 66 44"},
    {"BoxPaint", 0x10B4C0, 24, "53 57 56 41 54 41 55 48 8D 64 24 E0 48 89 CB 31 C9 E8 DA 8E 10 00 B9 15"},
    {"FigureTakes", 0x134190, 24, "53 57 56 41 54 48 8D 64 24 D8 48 89 CB 31 F6 81 FA 01 FB 00 00 0F 85 A5"},
    {"FigureGets", 0x1370C0, 24, "53 57 56 41 54 41 55 48 8D 64 24 90 66 0F 7F 74 24 60 48 89 4C 24 38 48"},
    {"Weight", 0x101530, 24, "53 48 8D 64 24 E0 89 CB 89 D8 25 00 00 00 C0 76 15 89 D9 BA 00 00 00 10"},
    {"ItemOf", 0x1056B0, 24, "83 F9 01 73 03 31 C0 C3 48 8B 15 81 A4 3E 00 4C 8B 42 10 21 C9 48 6B D1"},
    {"TakeOut", 0x10FAF0, 24, "53 56 48 8D 64 24 D8 48 89 CB 89 D6 48 8B 93 60 01 00 00 48 63 C6 48 6B"},
    {"NoteLater", 0x10EC00, 24, "53 56 48 8D 64 24 D8 89 CB 89 D6 83 3D 8E 0F 3E 00 00 7E 20 8B 0D 86 0F"},
    {"NoteGone", 0x10EBA0, 24, "48 8D 64 24 D8 83 3D F4 0F 3E 00 00 7E 17 8B 0D EC 0F 3E 00 E8 37 75 F1"},
    {"Look", 0xF1420, 24, "53 48 8D 64 24 D0 48 89 CB 48 8D 4C 24 20 BA 20 00 00 00 E8 38 D9 F1 FF"},
    {"Bounds", 0x5D160, 24, "53 56 48 8D 64 24 D8 48 89 CB 48 83 BB B0 02 00 00 00 74 09 48 8B B3 B0"},
    {"Steps", 0x165190, 24, "48 8D 64 24 D8 48 89 C8 48 8B 90 A0 10 00 00 F3 0F 10 82 90 00 00 00 0F"},
    {"Race", 0x24EFD0, 24, "53 56 48 8D 64 24 B8 89 CA 31 F6 48 8B 0D FE 47 36 00 E8 D9 FC 01 00 89"},
    {"Shares", 0x1CAF0, 24, "66 0F 7F 74 24 E8 66 0F 7F 7C 24 D8 66 44 0F 7F 44 24 C8 F3 0F 7E 22 F3"},
    {"Link", 0x8AC10, 24, "55 48 89 E5 48 8D A4 24 10 FF FF FF 48 89 9D 30 FF FF FF 48 89 BD 38 FF"},
    {"Ray", 0x8FB30, 24, "55 48 89 E5 48 8D A4 24 90 FE FF FF 48 89 9D B8 FE FF FF 48 89 BD C0 FE"},
    {"RayCall", 0x11A790, 14, "48 8B 48 18 4C 8D 4C 24 30 E8 92 53 F7 FF"},
    {"Taken", 0x11A590, 24, "30 C0 8B 51 0C 83 E2 10 0F 84 EB 00 00 00 66 90 48 89 CA 44 8B 42 08 41"},
    {"TooHeavy", 0x11A640, 26, "81 E2 00 02 00 00 75 14 F3 41 0F 5A 41 54 66 0F 2F 05 5A 7F 1F 00 7A 04 72 2F"},
    {"Grab", 0x11A690, 24, "53 57 56 41 54 41 55 41 56 41 57 48 8D A4 24 70 FF FF FF 48 89 8C 24 88"},
    {"Feeling", 0xA9C80, 24, "53 56 48 8D 64 24 D8 48 89 CB 48 89 D6 48 8B 96 A0 10 00 00 48 8B 8B A0"},
    {"Narrator", 0x1C2D60, 24, "53 48 8D 64 24 E0 48 89 CB 8B 05 C1 72 3A 00 83 E8 01 85 C0 0F 8C 66 00"},
    {"SoundSet", 0xCCB60, 24, "55 48 89 E5 48 8D 64 24 90 48 89 5D B8 48 89 4D F8 48 8D 05 28 72 1E 00"},
    {"Sound", 0xCD390, 24, "55 48 89 E5 48 8D 64 24 90 48 89 5D B0 48 89 7D B8 48 89 75 C0 4C 89 65"},
    {"Queue", 0x1A890, 24, "53 57 56 48 8D 64 24 E0 48 89 CB 48 89 D6 4C 89 C7 48 83 BB 08 08 00 00"},
    {"Mode", 0x2143B0, 24, "48 8D 64 24 D8 89 C8 3B 05 F3 DD 39 00 0F 84 09 01 00 00 90 89 05 E6 DD"},
    {"Font", 0x27080, 24, "48 8D 64 24 D8 48 89 C8 48 89 05 E1 35 47 00 48 8B 40 30 48 3B 05 66 45"},
    {"Text", 0x27180, 24, "53 57 56 41 54 48 8D 64 24 98 66 0F 7F 74 24 20 66 44 0F 7F 44 24 30 66"},
    {"Colour", 0x1F9AD0, 24, "88 0D BA 52 3B 00 88 15 B5 52 3B 00 44 88 05 AF 52 3B 00 44 88 0D A9 52"},
};

#define I32AT(p, o) (*(int *)((BYTE *)(p) + (o)))
#define I16AT(p, o) (*(short *)((BYTE *)(p) + (o)))

#define BAG 0x3174E8        /* TInventory */
#define PICKER 0x351638     /* TPhysiquePicker: the square of the window where a character is made */
#define BOX 0x310590        /* TGUIItemContainer */
#define FIGURE 0x317308     /* TCharacterView */
#define ROWS 0x2B93D0       /* the words and buttons of the bag: 4 of 0x68 bytes */
#define ROW 0x68
#define UNIT 0x2AD3F0       /* the unit of the game's windows, pixels: 4, more when they are made larger */
#define FONT 0x49A8E0
#define HERO 0x4F0890       /* the record of the player's character */
#define ONE_THING 0x2B7290  /* the heaviest thing that goes into a bag: 50 */
#define LIGHTEST 0x3125B0   /* the mouse takes a thing of the level when one part of a kilogram's … is not less than this: 0.08, that is up to 12.5 kg */
#define MIXER 0x4EEC90
#define NOTE_TIMER 0x4EFBA0

/* the calls whose target becomes ours, the byte E8 is there: the figure of the bag is ready (two places); the mouse is pressed over the level: what is under it;
   it takes hold of something by a string (four) */
static const DWORD FigureCalls[] = {0x139C76, 0x139A3A}, RayCall = 0x11A799, PullCalls[] = {0x11A9D5, 0x11ACF5, 0x11B021, 0x11B0C4};

typedef void (*WindowFn)(BYTE *window);
typedef void (*FigureFn)(BYTE *window, BYTE *made);
typedef BYTE *(*ControlFn)(void *class_, __int64 make, BYTE *parent);
typedef void (*RowsFn)(BYTE *window, void *rows, int last, char own);
typedef DWORD (*MouseFn)(BYTE *control, BYTE *event, WORD what);
typedef int (*TakesFn)(BYTE *control, int kind);
typedef __int64 (*GetsFn)(BYTE *control, BYTE *drag, int how);
typedef void (*LinkFn)(BYTE *body, BYTE *to, const float *a, const float *b, float rest, float strength);
typedef char (*FilterFn)(BYTE *node);
typedef char (*RayFn)(void *view, float x, float y, BYTE *hit, FilterFn filter);

/* ------------------------------------------------------------------ the kit's wishes (eck_body.txt) */

/* what a body can do: how many times more than the game's own numbers; carries — the weight of all he has, in the game's units, one — the heaviest thing for the
   bag, lifts — kilograms of a thing of the level that he takes with the mouse, armour — how much of its burden he feels */
enum { CAN_HEALTH, CAN_SPEED, CAN_TEMPO, CAN_STRENGTH, CAN_BALANCE, CAN_ARMOUR, CAN_CARRY, CAN_ONE, CAN_LIFT, CANS };
enum { FRAIL, FAT, STRONG, LARGE, KINDS };

static float g_can[KINDS][CANS];
static int g_on, g_bag, g_trial, g_grow, g_numbers, g_told;
static float g_by_work = 1, g_by_food = 1;
static int g_start;
static float g_start_fat, g_start_soft;

typedef struct { DWORD id; float fat; int drink; char *name, *english; } Food;
static Food g_foods[256];
static int g_food_count;

enum { SAY_TITLE, SAY_FRAIL, SAY_FAT, SAY_STRONG, SAY_LARGE, SAY_MUSCLES, SAY_WEIGHT, SAY_FATNESS, SAY_NOW, SAY_STRONGER, SAY_FATTER, SAY_THINNER, SAY_ATE, SAY_DRANK, SAY_HEAVY, SAY_LIFTS, SAYS };
static const char *const SayNames[SAYS] = {"title", "frail", "fat", "strong", "large", "muscles", "weight", "fatness", "now", "stronger", "fatter", "thinner", "ate", "drank", "heavy", "lifts"};
static char *g_say[SAYS], *g_say_en[SAYS];
#define SAY(i) (WordsEnglish() && g_say_en[i] ? g_say_en[i] : g_say[i] ? g_say[i] : "")

static int Load(const wchar_t *dir)
{
    wchar_t path[MAX_PATH];
    char line[1024];
    FILE *f;
    int kinds = 0;
    _snwprintf_s(path, MAX_PATH, _TRUNCATE, L"%s\\eck_body.txt", dir);
    if (_wfopen_s(&f, path, L"rb") || !f)
        return 0;
    if (!fgets(line, sizeof line, f) || strncmp(line, "eck-body 1", 10))
    {
        Log("body off file=not-ours-or-newer");
        fclose(f);
        return 0;
    }
    while (fgets(line, sizeof line, f))
    {
        int n = (int)strcspn(line, "\r\n"), kind, i, at = 0, drink;
        float v[CANS], fat;
        DWORD id;
        line[n] = 0;
        if (sscanf_s(line, "bag %d", &g_bag) == 1 || sscanf_s(line, "trial %d", &g_trial) == 1 || sscanf_s(line, "told %d", &g_told) == 1 ||
            sscanf_s(line, "grow %d %f %f", &g_grow, &g_by_work, &g_by_food) == 3 || sscanf_s(line, "numbers %d", &g_numbers) == 1)
            continue;
        if (sscanf_s(line, "start %f %f", &g_start_fat, &g_start_soft) == 2)
            g_start = 1;
        else if (sscanf_s(line, "body %d %f %f %f %f %f %f %f %f %f", &kind, &v[0], &v[1], &v[2], &v[3], &v[4], &v[5], &v[6], &v[7], &v[8]) == 1 + CANS && kind >= 0 && kind < KINDS)
        {
            memcpy(g_can[kind], v, sizeof v);
            kinds |= 1 << kind;
        }
        else if (sscanf_s(line, "food %x %f %d %n", &id, &fat, &drink, &at) == 3 && at > 0 && g_food_count < 256)
        {
            Food *o = &g_foods[g_food_count++];
            o->id = id;
            o->fat = fat;
            o->drink = drink;
            o->name = GameString(line + at, n - at);
        }
        else if (sscanf_s(line, "en food %x %n", &id, &at) == 1 && at > 0)
        {
            for (i = 0; i < g_food_count; i++)
                if (g_foods[i].id == id)
                    g_foods[i].english = GameString(line + at, n - at);
        }
        else if (!strncmp(line, "say ", 4) || !strncmp(line, "en say ", 7))
        {
            int english = line[0] == 'e', from = english ? 7 : 4;
            for (i = 0; i < SAYS; i++)
            {
                int k = (int)strlen(SayNames[i]);
                if (!strncmp(line + from, SayNames[i], k) && line[from + k] == ' ')
                    (english ? g_say_en : g_say)[i] = GameString(line + from + k + 1, n - from - k - 1);
            }
        }
    }
    fclose(f);
    if (kinds != (1 << KINDS) - 1)
        g_numbers = 0;
    return 1;
}

/* ------------------------------------------------------------------ what a body is */

/* only a human's skin has the shapes of the builds */
static int Human(const BYTE *record)
{
    return record && (U32AT(record, 0x54) & 0xFF00) == 0;
}

static void Read(const BYTE *record, float *f, float *m)
{
    float x = F32AT(record, 0x2C), k;
    *m = 1 - F32AT(record, 0x30);
    *m = *m < 0 ? 0 : *m > 1 ? 1 : *m;
    k = x - *m / 2;
    k = k >= 0 ? k / (1 - *m / 2) : k > -0.0001f || *m < 0.001f ? 0 : k / (*m / 2);
    *f = k < -1 ? -1 : k > 1 ? 1 : k;
}

static float FatOf(float f, float m)
{
    return f < 0 ? m / 2 * (1 + f) : m / 2 + f * (1 - m / 2);
}

/* how much of each of the four he is */
static void Kinds(float f, float m, float of[KINDS])
{
    f = f < 0 ? 0 : f;
    of[FRAIL] = (1 - f) * (1 - m);
    of[FAT] = f * (1 - m);
    of[STRONG] = (1 - f) * m;
    of[LARGE] = f * m;
}

/* which of the four he is, -1 — none of them yet */
static int KindOf(float f, float m)
{
    float of[KINDS];
    int i, best = 0;
    Kinds(f, m, of);
    for (i = 1; i < KINDS; i++)
        if (of[i] > of[best])
            best = i;
    return of[best] >= 0.42f ? best : -1;
}

static void Can(const BYTE *record, float can[CANS])
{
    float f, m, of[KINDS];
    int i, k;
    Read(record, &f, &m);
    Kinds(f, m, of);
    for (i = 0; i < CANS; i++)
    {
        can[i] = 0;
        for (k = 0; k < KINDS; k++)
            can[i] += of[k] * g_can[k][i];
    }
}

/* the body of the player's character: his own also while the player leads another's; NULL — not in a level */
static BYTE *Mine(void)
{
    BYTE *own = PTRAT(GAME(POSSESSED), 0), *who = own ? own : PTRAT(GAME(PLAYER), 0), *record = who ? PTRAT(who, 0x10A0) : NULL;
    return record && record == PTRAT(GAME(HERO), 0) ? who : NULL;
}

/* ------------------------------------------------------------------ words, sounds */

/* a text in a buffer as the game's language keeps it */
typedef struct { WORD page, size; DWORD rest; __int64 owners, length; char text[200]; } Line;

static void Say(Line *l, const char *format, ...)
{
    va_list args;
    int n;
    va_start(args, format);
    n = _vsnprintf_s(l->text, sizeof l->text, _TRUNCATE, format, args);
    va_end(args);
    l->page = 0;
    l->size = 1;
    l->rest = 0;
    l->owners = -1;
    l->length = n >= 0 ? n : (int)strlen(l->text);
}

static int Wide(const Line *l)
{
    BYTE *font = PTRAT(GAME(FONT), 0);
    int w = 0;
    __int64 i;
    for (i = 0; font && i < l->length; i++)
        w += *(short *)(font + 0x50 + (BYTE)l->text[i] * 2);
    return w;
}

static void Write(float x, float y, const Line *l, DWORD colour)
{
    BYTE *font = PTRAT(GAME(FONT), 0);
    if (!font || l->length <= 0)
        return;
    ((void (*)(int))GAME(0x2143B0))(2);
    ((void (*)(BYTE *))GAME(0x27080))(font);
    ((void (*)(BYTE, BYTE, BYTE, BYTE))GAME(0x1F9AD0))((BYTE)(colour >> 24), (BYTE)(colour >> 16), (BYTE)(colour >> 8), (BYTE)colour);
    ((__int64 (*)(float, float, const char *))GAME(0x27180))(floorf(x), floorf(y), l->text);
}

/* a line among the game's own, in the main thread */
static char Tell(void *data)
{
    __try
    {
        ((char (*)(const char *, DWORD))GAME(0x1C2D60))((const char *)data, 0);
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
    }
    return 0;
}

static void TellLater(const char *format, ...)
{
    char text[200];
    va_list args;
    int n;
    char *s;
    va_start(args, format);
    n = _vsnprintf_s(text, sizeof text, _TRUNCATE, format, args);
    va_end(args);
    if (n < 0)
        n = (int)strlen(text);
    /* the game keeps the line as long as it shows it: this one stays, there are a few hundred in a whole story */
    if (n > 0 && (s = GameString(text, n)) != NULL)
        ((QueueFn)GAME(0x1A890))(GAME(MAIN_QUEUE), Tell, s);
}

static void Sound(const char *name, int n, const BYTE *who)
{
    static struct { const char *name; void *set; } known[4];
    int i;
    for (i = 0; i < 4 && known[i].name && known[i].name != name; i++)
        ;
    if (i == 4)
        return;
    if (!known[i].name)
    {
        known[i].name = name;
        known[i].set = ((void *(*)(const char *))GAME(0xCCB60))(GameString(name, n));
    }
    if (known[i].set && *(int *)known[i].set > 0 && PTRAT(GAME(MIXER), 0))
        ((void (*)(void *, void *, const float *, float, float, DWORD))GAME(0xCD390))(PTRAT(GAME(MIXER), 0), known[i].set, (const float *)(who + 0xAB4), 0.7f, 1, 0);
}

/* ------------------------------------------------------------------ the look: in the main thread the skin, in the world's the joints */

#define BONES 18
#define SHAPES 11

/* what the skin's shapes weigh for a build (FUN_1000ec050, FUN_100292c60): 0 thin, 1 fat, 2 muscles, 3 wiry, 4 age, 5 a woman, 6 a woman wasted by rot, 10 height */
static void Shapes(const BYTE *record, float x, float soft, float w[SHAPES])
{
    float height = F32AT(record, 0x34), age = F32AT(record, 0x38), rot = F32AT(record, 0x90), m, waste;
    rot *= rot;
    memset(w, 0, SHAPES * sizeof *w);
    w[10] = height;
    x = x < 0 ? 0 : x > 1 ? 1 : x;
    m = 1 - (soft < 0 ? 0 : soft > 1 ? 1 : soft);
    if (x > 0.5f)
        x = (x - 0.5f) * 0.8f + 0.5f;
    if (x > 0)
        x = (1 - height) * 0.05f + x * 0.9f;
    waste = x >= 0.5f ? 1.5f : x * 2 + 0.5f;
    x -= rot * 0.25f;
    if (x > 0.5f)
    {
        float fat = x * 2 - 1;
        w[1] = (1 - m * 0.25f) * fat;
        w[2] = (1 - fat * 0.5f) * m;
    }
    else
    {
        float middle = x * 2;
        w[0] = (1 - m) * (1 - middle);
        w[2] = middle * m;
        w[3] = (1 - middle) * m;
    }
    if (U32AT(record, 0x54) & 1)
    {
        w[5] = 1;
        w[6] = rot * waste * 0.5f;
    }
    w[4] = (1 - (w[6] + w[0]) * 0.3f) * age;
    w[0] *= 1 - age * 0.3f;
    w[4] = w[4] * (1 - age * 0.3f) + rot * 0.5f;
}

/* the bones of a race's model by their numbers */
static void Bones(BYTE *node, BYTE *bones[BONES + 1], int depth)
{
    int n = I32AT(node, 0x17C), last = I32AT(node, 0x118), i;
    if (n > 0 && n <= BONES && !bones[n])
        bones[n] = node;
    for (i = 0; i <= last && i < 64 && depth < 24; i++)
        if (PTRAT(PTRAT(node, 0x120), i * 8))
            Bones(PTRAT(PTRAT(node, 0x120), i * 8), bones, depth + 1);
}

/* the shapes of a bone's piece of the skin: +8 its joint, +0x14 its points, a number, then for each shape how far the joint and each of the points go
   (FUN_1000dd1a0); NULL — it has none */
static const BYTE *ShapesOf(const BYTE *bone, int *points)
{
    const BYTE *skin = PTRAT(bone, 0x138), *shapes = skin ? PTRAT(skin, 0x1C0) : NULL, *mesh = skin ? PTRAT(skin, 0x280) : NULL;
    if (!shapes || !mesh || U32AT(shapes, 0) != 0xEDC0C589u || I32AT(shapes, 0x14 + I32AT(mesh, 0xC) * 12) != SHAPES)
        return NULL;
    *points = I32AT(mesh, 0xC);
    return shapes;
}

/* how far a bone's joint goes in the model's space when the shapes weigh so much more or less (FUN_1000dd090) */
static int Goes(const BYTE *bone, const float w[SHAPES], float out[3])
{
    int n = 0, k, i;
    const BYTE *shapes = ShapesOf(bone, &n);
    const float *at;
    out[0] = out[1] = out[2] = 0;
    if (!shapes)
        return 0;
    at = (const float *)(shapes + 0x18 + n * 12);
    for (k = 0; k < SHAPES; k++, at += 3 + n * 3)
        for (i = 0; i < 3; i++)
            out[i] += at[i] * w[k];
    return 1;
}

/* the pieces of the skin that are this body's own, in the shape of two numbers: the game takes them into the one skin that is seen, and does not touch them
   itself after the body has been made */
static void Flesh(BYTE *who, const float w[SHAPES])
{
    int parts = I32AT(who, 0x910), n = 0, i, k, p;
    for (i = 0; i < parts && i < 64; i++)
    {
        BYTE *part = PTRAT(PTRAT(who, 0x918), i * 8), *node = part ? PTRAT(part, 0x18) : NULL, *skin = node ? PTRAT(node, 0x138) : NULL;
        const BYTE *shapes = skin == node && skin ? ShapesOf(node, &n) : NULL;
        const float *from, *by;
        float *to;
        if (!shapes || I32AT(node, 0x17C) < 1 || (to = (float *)PTRAT(PTRAT(skin, 0x280), 0x10)) == NULL)
            continue;
        from = (const float *)(shapes + 0x14);
        for (p = 0; p < n * 3; p++)
        {
            float at = from[p];
            for (k = 0, by = from + n * 3 + 4; k < SHAPES; k++, by += 3 + n * 3)
                at += by[p] * w[k];
            to[p] = at;
        }
        /* its bounds (FUN_1000dd1a0 calls it last) */
        ((void (*)(BYTE *))GAME(0x5D160))(skin);
    }
}

/* a body that has been made to these two numbers, and its joints on their way to where the next ones have them. Two bodies: the one in the level — the thread of
   the world's steps cares for it — and the figure of the open bag, which is a body in a small world of its own: the main thread does, as it draws the bag */
typedef struct
{
    BYTE *who;
    float fat, soft;
    int left, count;
    struct { BYTE *part, *parent; float by[3], shares[4]; } bones[BONES];
} Shaped;
static Shaped g_body, g_figure;

static int JointsBegin(Shaped *s, BYTE *record, float fat, float soft)
{
    BYTE *who = s->who;
    BYTE *race = ((BYTE *(*)(int))GAME(0x24EFD0))((int)((U32AT(record, 0x54) >> 8) & 0xFF) + 1), *model = race ? PTRAT(race, 0x110) : NULL, *bones[BONES + 1] = {0};
    float now[SHAPES], then[SHAPES], goes[BONES + 1][3], most = 0;
    int parts = I32AT(who, 0x910), i, k;
    if (!model)
        return 0;
    Bones(model, bones, 0);
    Shapes(record, s->fat, s->soft, now);
    Shapes(record, fat, soft, then);
    for (i = 0; i < SHAPES; i++)
        then[i] -= now[i];
    for (i = 1; i <= BONES; i++)
        if (!bones[i] || !Goes(bones[i], then, goes[i]))
            return 0;
    s->count = 0;
    for (i = 0; i < parts && s->count < BONES; i++)
    {
        BYTE *part = PTRAT(PTRAT(who, 0x918), i * 8), *parent = part ? PTRAT(part, 0x428) : NULL;
        int n = part ? I32AT(PTRAT(part, 0x18), 0x17C) : 0, p = parent && parent != part ? I32AT(PTRAT(parent, 0x18), 0x17C) : 0;
        const float *turn;
        float d[3], by[3], zero[3] = {0, 0, 0}, at[4], from[4];
        if (n < 1 || n > BONES || p < 1 || p > BONES)
            continue;
        turn = (const float *)(bones[p] + 0x40);
        for (k = 0; k < 3; k++)
            d[k] = goes[n][k] - goes[p][k];
        for (k = 0; k < 3; k++)
        {
            by[k] = d[0] * turn[k * 3] + d[1] * turn[k * 3 + 1] + d[2] * turn[k * 3 + 2];
            if (fabsf(by[k]) > most)
                most = fabsf(by[k]);
        }
        /* a place of a body is kept by its shares of the body's four points: linear, so a way of it is the same for every place */
        ((void (*)(float *, const float *, const float *))GAME(0x1CAF0))(at, by, (const float *)(parent + 0x58));
        ((void (*)(float *, const float *, const float *))GAME(0x1CAF0))(from, zero, (const float *)(parent + 0x58));
        for (k = 0; k < 4; k++)
            s->bones[s->count].shares[k] = at[k] - from[k];
        memcpy(s->bones[s->count].by, by, sizeof by);
        s->bones[s->count].part = part;
        s->bones[s->count].parent = parent;
        s->count++;
    }
    if (!(most < 8))
        return 0;
    /* half a millimetre in a step of the world at most: nobody stumbles over that */
    s->left = (int)(most / 0.05f) + 12;
    for (i = 0; i < s->count; i++)
        for (k = 0; k < 4; k++)
        {
            s->bones[i].shares[k] /= s->left;
            if (k < 3)
                s->bones[i].by[k] /= s->left;
        }
    return 1;
}

static void JointsStep(Shaped *s)
{
    int i, j, k;
    s->left--;
    for (i = 0; i < s->count; i++)
    {
        BYTE *part = s->bones[i].part, *node = PTRAT(part, 0x18), *links = PTRAT(part, 0x320), *others = PTRAT(part, 0x5A0);
        for (j = 0; j < I32AT(part, 0x31C) && links; j++)
        {
            float *b = (float *)(links + j * 0x68 + 0x10), *o = others ? (float *)(others + j * 0x10) : NULL;
            if (PTRAT(links, j * 0x68 + 0x30) != s->bones[i].parent || !(U32AT(links, j * 0x68 + 0x38) & 0x10000))
                continue;
            for (k = 0; k < 4; k++)
            {
                b[k] += s->bones[i].shares[k];
                if (o)
                    o[k] += s->bones[i].shares[k];
            }
        }
        for (k = 0; k < 3; k++)
        {
            F32AT(node, 0x94 + k * 4) += s->bones[i].by[k];
            F32AT(part, 0x300 + k * 4) += s->bones[i].by[k];
        }
    }
}

/* in the main thread: the skin and the clothes anew, as the game does when he changes them — by a job for its other thread, nothing waits for it. (The whole
   body made anew, FUN_1000f13c0, as in the window where a character is made, throws one who stands in the level off his feet) */
static char Skin(void *data)
{
    __try
    {
        Shaped *s = (Shaped *)data;
        BYTE *who = s->who, *record = who ? PTRAT(who, 0x10A0) : NULL;
        float w[SHAPES];
        if (record)
        {
            Shapes(record, s->fat, s->soft, w);
            Flesh(who, w);
            ((void (*)(BYTE *))GAME(0xF1420))(who);
        }
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("body fault skin");
    }
    return 0;
}

/* the body follows the record when the change can be seen; 1 — it has begun */
static int Follow(Shaped *s, BYTE *record)
{
    float fat = F32AT(record, 0x2C), soft = F32AT(record, 0x30);
    if (s->left > 0 || (fabsf(fat - s->fat) < 0.02f && fabsf(soft - s->soft) < 0.02f))
        return 0;
    if (JointsBegin(s, record, fat, soft))
    {
        s->fat = fat;
        s->soft = soft;
        ((QueueFn)GAME(0x1A890))(GAME(MAIN_QUEUE), Skin, s);
        return 1;
    }
    Log("body joints stay");
    s->left = 0;
    s->fat = fat;
    s->soft = soft;
    return 1;
}

static void Made(Shaped *s, BYTE *who, BYTE *record)
{
    memset(s, 0, sizeof *s);
    s->who = who;
    s->fat = F32AT(record, 0x2C);
    s->soft = F32AT(record, 0x30);
}

/* ------------------------------------------------------------------ what he can do */

static struct
{
    BYTE *who, *speeds_of;
    float base[6], set[6], armour, speeds[0x1A0 / 4];
} g_held;

/* the game's own numbers of a character and ours over them; one that is no more what was set last has been given anew by the game: it is the base again */
static float Over(BYTE *who, int which, int at, float k, float plus)
{
    float now = F32AT(who, at);
    if (now != g_held.set[which])
        g_held.base[which] = now;
    g_held.set[which] = plus != 0 || which == 4 ? g_held.base[which] + plus : g_held.base[which] * k;
    F32AT(who, at) = g_held.set[which];
    return g_held.set[which];
}

static void Numbers(BYTE *who, BYTE *record)
{
    float can[CANS], was;
    int g;
    Can(record, can);
    /* two numbers the game has for everybody: they are of the one the player leads now — in another's body the game's own */
    g = PTRAT(GAME(POSSESSED), 0) ? 50 : (int)(can[CAN_ONE] + 0.5f);
    if (I32AT(GAME(ONE_THING), 0) != g)
        I32AT(GAME(ONE_THING), 0) = g;
    *(double *)GAME(LIGHTEST) = PTRAT(GAME(POSSESSED), 0) ? 0.08 : 1 / (double)(can[CAN_LIFT] > 1 ? can[CAN_LIFT] : 1);
    if (g_held.who != who)
    {
        memset(&g_held, 0, sizeof g_held);
        g_held.who = who;
        for (g = 0; g < 6; g++)
            g_held.set[g] = -1e9f;
    }
    /* health: what is left stays the same share of the whole */
    was = F32AT(who, 0x103C);
    Over(who, 0, 0x103C, can[CAN_HEALTH], 0);
    if (was > 0 && F32AT(who, 0x103C) != was)
    {
        float k = F32AT(who, 0x103C) / was;
        F32AT(who, 0xD5C) *= k;
        F32AT(who, 0xD58) *= k;
    }
    /* a quickening or a strength of a power is over ours for a time and gives back what it has found */
    if (!Boosted(who, 0) && PTRAT(who, 0x12C0))
    {
        BYTE *mine = (BYTE *)g_held.speeds + 0x18;
        WaterHandsOff(who);
        if (PTRAT(who, 0x12C0) != mine)
        {
            g_held.speeds_of = PTRAT(who, 0x12C0) - 0x18;
            memcpy(g_held.speeds, g_held.speeds_of, sizeof g_held.speeds);
            PTRAT(who, 0x12C0) = mine;
        }
        for (g = 0; g < 4; g++)
            g_held.speeds[6 + g * 5] = ((const float *)g_held.speeds_of)[6 + g * 5] * can[CAN_SPEED];
    }
    if (!Boosted(who, 1) && !(U32AT(who, 0xDF4) & 0x200))
        Over(who, 1, 0xDCC, can[CAN_TEMPO], 0);
    if (!Boosted(who, 2))
    {
        Over(who, 2, 0x998, can[CAN_STRENGTH], 0);
        /* the game does not take more than 1.5 of the strength of the legs */
        was = F32AT(who, 0x410) != g_held.set[3] ? F32AT(who, 0x410) : g_held.base[3];
        Over(who, 3, 0x410, was < 1.5f && was * can[CAN_STRENGTH] > 1.5f ? 1.5f / was : can[CAN_STRENGTH], 0);
    }
    Over(who, 4, 0xB10, 1, can[CAN_BALANCE]);
    /* the burden of what he wears: the game counts it when his clothes change; the weapon and the length of his steps hang on it */
    was = F32AT(who, 0x11A8);
    if (was != g_held.set[5] || fabsf(can[CAN_ARMOUR] - g_held.armour) > 0.01f)
    {
        g_held.armour = can[CAN_ARMOUR];
        Over(who, 5, 0x11A8, can[CAN_ARMOUR], 0);
        if (F32AT(who, 0x11A8) > 1)
            F32AT(who, 0x11A8) = g_held.set[5] = 1;
        if (!(U32AT(who, 0xDF4) & 0x22))
            ((void (*)(BYTE *))GAME(0x165190))(who);
    }
}

/* ------------------------------------------------------------------ the growth */

static struct
{
    BYTE *who;
    DWORD looked, stepped;
    float at[3], walked;
    int was, blows, idle_blows, kind, tens, fat_tens;
} g_life;
static volatile LONG g_worked;     /* techniques done since the last look (eck_abilities.c) */
static volatile LONG g_asked;      /* the mouse has moved the star: the look follows at once */

void BodyWorked(BYTE *who)
{
    if (g_on && who == PTRAT(GAME(PLAYER), 0) && !PTRAT(GAME(POSSESSED), 0))
        InterlockedIncrement(&g_worked);
}

static void Told(float f, float m, int quiet)
{
    int kind = KindOf(f, m), tens = (int)(m * 10 + 0.001f), fat_tens = (int)((f < 0 ? 0 : f) * 10 + 0.001f);
    if (!quiet && kind >= 0 && kind != g_life.kind)
        TellLater(SAY(SAY_NOW), SAY(SAY_FRAIL + kind));
    else if (!quiet && tens > g_life.tens)
        TellLater(SAY(SAY_STRONGER), tens * 10);
    else if (!quiet && fat_tens > g_life.fat_tens)
        TellLater(SAY(SAY_FATTER), fat_tens * 10);
    else if (!quiet && fat_tens < g_life.fat_tens && f * 10 - fat_tens < 0.7f)
        TellLater(SAY(SAY_THINNER), (int)(f * 100 + 0.5f));
    if (kind >= 0)
        g_life.kind = kind;
    g_life.tens = tens;
    if (fat_tens > g_life.fat_tens || f * 10 - fat_tens < 0.7f)
        g_life.fat_tens = fat_tens;
}

/* sets what he is: the record at once, the look when the change can be seen */
static void Become(BYTE *who, BYTE *record, float f, float m, int quiet)
{
    f = f < -1 ? -1 : f > 1 ? 1 : f;
    m = m < 0 ? 0 : m > 1 ? 1 : m;
    F32AT(record, 0x30) = 1 - m;
    F32AT(record, 0x2C) = FatOf(f, m);
    if (g_life.who == who)
        Told(f, m, quiet);
}

/* each step of the world */
static void Live(DWORD now)
{
    BYTE *who = Mine(), *record;
    float f, m, x, z, d;
    int state;
    if (!who || !Alive(who) || !*(volatile DWORD *)GAME(IN_LEVEL))
    {
        g_life.who = NULL;
        g_body.who = NULL;
        return;
    }
    record = PTRAT(who, 0x10A0);
    if (g_life.who != who || now < g_life.looked)
    {
        /* a level has begun, or a save was opened: his body has just been made by the record */
        memset(&g_life, 0, sizeof g_life);
        g_life.who = who;
        g_life.looked = now;
        g_life.kind = -1;
        memcpy(g_life.at, who + 0xAB4, 12);
        Made(&g_body, who, record);
        Read(record, &f, &m);
        Told(f, m, 1);
        Log("body of the hero fat %.3f muscles %.3f record %.3f %.3f", f, m, g_body.fat, g_body.soft);
    }
    if (now == g_life.stepped)
        return;
    g_life.stepped = now;
    if (g_body.left > 0)
        JointsStep(&g_body);
    state = (int)U32AT(who, 0xDF4);
    if ((state & 2) && !(g_life.was & 2))
    {
        if (PTRAT(GAME(POSSESSED), 0) == NULL && FoeBefore(who, 400, 2))
            g_life.blows++;
        else
            g_life.idle_blows++;
    }
    g_life.was = state;
    if (now - g_life.looked < 250 && !g_asked)
        return;
    g_life.looked = now;
    x = F32AT(who, 0xAB4) - g_life.at[0];
    z = F32AT(who, 0xABC) - g_life.at[2];
    d = sqrtf(x * x + z * z);
    memcpy(g_life.at, who + 0xAB4, 12);
    Read(record, &f, &m);
    if (g_grow && Human(record) && !PTRAT(GAME(POSSESSED), 0))
    {
        LONG done = InterlockedExchange(&g_worked, 0);
        float metres = d < 300 && !(state & 0xB00) ? d * 0.01f : 0, work, burnt;
        /* the first of the muscles come sooner than the last */
        work = (metres / 20000 + g_life.blows / 1500.0f + g_life.idle_blows / 9000.0f + done / 800.0f) * (1 - 0.6f * m) * g_by_work;
        burnt = (metres / 60000 + (g_life.blows + g_life.idle_blows + done) / 6000.0f) * g_by_work;
        if (work > 0 || (burnt > 0 && f > 0))
            Become(who, record, f <= 0 ? f : f > burnt ? f - burnt : 0, m + work, 0);
        g_life.walked += metres;
    }
    g_life.blows = g_life.idle_blows = 0;
    if (g_numbers && Human(record))
        Numbers(who, record);
    /* the look: a change that can be seen, one at a time */
    if (Human(record) && !(state & 0x222) && Follow(&g_body, record))
    {
        Read(record, &f, &m);
        Log("body looks fat %.3f muscles %.3f record %.3f %.3f steps %d walked %.0f m", f, m, g_body.fat, g_body.soft, g_body.left, g_life.walked);
    }
    InterlockedExchange(&g_asked, 0);
}

static volatile ULONGLONG g_ticked;

static char Tick(void *data)
{
    static int faults;
    (void)data;
    g_ticked = GetTickCount64();
    __try
    {
        Live(SIM_NOW());
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        g_body.left = 0;
        if (faults++ < 5)
            Log("body fault step");
    }
    ((QueueFn)GAME(0x1A890))(GAME(SIM_QUEUE), Tick, NULL);
    return 0;
}

/* from the module's loop: the step is put in again when a full queue lost it */
void BodyWatch(void)
{
    static DWORD clock;
    static ULONGLONG moved;
    DWORD now;
    if (!g_on)
        return;
    now = SIM_NOW();
    if (now == clock)
        moved = 0;
    else
    {
        clock = now;
        if (!moved)
            moved = GetTickCount64();
        if (GetTickCount64() - g_ticked > 3000 && GetTickCount64() - moved > 3000)
        {
            g_ticked = GetTickCount64();
            Log("body tick again");
            ((QueueFn)GAME(0x1A890))(GAME(SIM_QUEUE), Tick, NULL);
        }
    }
}

/* ------------------------------------------------------------------ food */

static const Food *FoodOf(DWORD id)
{
    int i;
    for (i = 0; i < g_food_count; i++)
        if (g_foods[i].id == id)
            return &g_foods[i];
    return NULL;
}

/* in the main thread; the numbers of the record are read by the other one: a value is written whole */
static void Eat(BYTE *who, const Food *food)
{
    BYTE *record = PTRAT(who, 0x10A0);
    float f, m;
    if (food->drink)
        Sound("lqda_pour", 9, who);
    else
        Sound("foleyclt", 8, who);
    TellLater(SAY(food->drink ? SAY_DRANK : SAY_ATE), WordsEnglish() && food->english ? food->english : food->name ? food->name : "");
    if (!record || !g_grow || !Human(record))
        return;
    Read(record, &f, &m);
    Become(who, record, f + food->fat * g_by_food, m, 1);
    Read(record, &f, &m);
    Log("body fed %X fat %.3f muscles %.3f", food->id, f, m);
    InterlockedExchange(&g_asked, 1);
}

/* ------------------------------------------------------------------ the bag */

static BYTE g_square[0x1D0]; /* the class of the square with ways of ours in it */

static BYTE *BagOf(BYTE *control)
{
    BYTE *window = control ? PTRAT(control, 0xA0) : NULL;
    return window && PTRAT(window, 0) == GAME(BAG) ? window : NULL;
}

#define EDGE 0.035f
#define PALE 0xD8D0BCFFu
#define DIM 0x8C8880C0u

static void SquarePaint(BYTE *square)
{
    BYTE *window = BagOf(square), *who = window ? PTRAT(window, 0x160) : NULL, *record = who ? PTRAT(who, 0x10A0) : NULL;
    float w = (float)(I32AT(square, 0x44) - I32AT(square, 0x30)), h = (float)(I32AT(square, 0x3C) - I32AT(square, 0x40)), f = 0, m = 0;
    int unit = I32AT(GAME(UNIT), 0), kind, i;
    if (record)
    {
        Read(record, &f, &m);
        if (I32AT(square, 0x6C) != -1 || !g_trial)
        {
            /* the star is seen whole at the very edges too */
            f = f < 0 ? 0 : f;
            F32AT(square, 0x158) = EDGE + (1 - 2 * EDGE) * f;
            F32AT(square, 0x15C) = EDGE + (1 - 2 * EDGE) * (1 - m);
        }
    }
    ((WindowFn)GAME(0x292AF0))(square);
    __try
    {
        Line l;
        if (!record)
            __leave;
        if (g_figure.who && g_figure.who == PTRAT(PTRAT(window, 0x158), 0x2E0) && who == Mine())
        {
            if (g_figure.left > 0)
                JointsStep(&g_figure);
            else
                Follow(&g_figure, record);
        }
        kind = KindOf(f, m);
        for (i = 0; i < KINDS; i++)
        {
            /* a text stands on its line */
            float x = unit * 1.5f, y = i == STRONG || i == LARGE ? unit * 4.5f : h - unit * 2;
            Say(&l, "%s", SAY(SAY_FRAIL + i));
            if (i == FAT || i == LARGE)
                x = w - x - Wide(&l);
            Write(x, y, &l, i == kind ? PALE : DIM);
        }
        Say(&l, "%s %d%%", SAY(SAY_MUSCLES), (int)(m * 100 + 0.5f));
        Write(w / 2 - Wide(&l) / 2, unit * 9.5f, &l, PALE);
        Say(&l, "%s %d%%", SAY(SAY_FATNESS), (int)(f * 100 + 0.5f));
        Write(w - unit * 1.5f - Wide(&l), h / 2 - unit * 1.5f, &l, PALE);
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
    }
}

/* the star goes with the mouse only in the kit's own test copy: to see every body at once */
static DWORD SquarePressed(BYTE *square, BYTE *event, WORD what)
{
    BYTE *window = BagOf(square), *who = window ? PTRAT(window, 0x160) : NULL;
    if (g_trial && who && who == Mine() && Human(PTRAT(who, 0x10A0)))
        return ((MouseFn)GAME(0x292BE0))(square, event, what);
    return ((MouseFn)GAME(0x2DBC0))(square, event, what);
}

static void SquareMoved(BYTE *square)
{
    BYTE *window = BagOf(square), *who = window ? PTRAT(window, 0x160) : NULL;
    if (!g_trial || !who || who != Mine())
        return;
    Become(who, PTRAT(who, 0x10A0), max(0, (F32AT(square, 0x158) - EDGE) / (1 - 2 * EDGE)), 1 - (F32AT(square, 0x15C) - EDGE) / (1 - 2 * EDGE), 1);
    InterlockedExchange(&g_asked, 1);
}

static DWORD SquareLeft(BYTE *square, BYTE *event, WORD what)
{
    return ((MouseFn)GAME(0x2DF60))(square, event, what);
}

static DWORD SquareKeys(BYTE *square, DWORD what)
{
    (void)square;
    (void)what;
    return 0;
}

/* all he has: what is worn and what the bag's list holds — the things in his hands stand in it too, marked and not drawn */
static int Carried(BYTE *box, BYTE *record)
{
    typedef BYTE (*WeightFn)(DWORD id);
    WeightFn weight = (WeightFn)GAME(0x101530);
    int sum = 0, i;
    for (i = 0; i < I32AT(record, 0x84) && i < 200; i++)
        sum += weight(U32AT(PTRAT(record, 0x88), i * 8) & 0x3FFFFFFF);
    for (i = 0; i < I32AT(box, 0x158) && i < 1000; i++)
        sum += weight(U32AT(PTRAT(box, 0x160), i * 0x18 + 8));
    return sum;
}

/* how much a bag may hold: by the body of whoever's it is */
static void Allow(BYTE *box, BYTE *record)
{
    float can[CANS];
    if (!g_numbers || !Human(record))
        return;
    Can(record, can);
    I32AT(box, 0x1FC) = (int)(can[CAN_ONE] + 0.5f);
    I32AT(box, 0x200) = (int)(can[CAN_CARRY] + 0.5f);
}

static void BoxPaint(BYTE *box)
{
    BYTE *window = BagOf(box);
    ((WindowFn)GAME(0x10B4C0))(box);
    __try
    {
        BYTE *who = window ? PTRAT(window, 0x160) : NULL, *record = who ? PTRAT(who, 0x10A0) : NULL;
        int unit = I32AT(GAME(UNIT), 0), h = I32AT(box, 0x3C) - I32AT(box, 0x40), w = I32AT(box, 0x44) - I32AT(box, 0x30), has;
        Line l;
        if (!record || !g_bag || PTRAT(window, 0x168) != box || h < 100 * unit)
            __leave;
        /* the burden is shown by the figure's own number: his is the one that counts */
        if (g_numbers && who == Mine() && PTRAT(window, 0x98))
            F32AT(PTRAT(window, 0x98), 0xA0) = F32AT(who, 0x11A8) * 10;
        has = Carried(box, record);
        Allow(box, record);
        I32AT(box, 0x204) = has;
        Say(&l, SAY(SAY_WEIGHT), has, I32AT(box, 0x200));
        Write((float)(w - Wide(&l) - 2 * unit), h - 2.5f * unit, &l, has > I32AT(box, 0x200) ? 0xE0604CFFu : DIM);
        if (g_numbers && Human(record))
        {
            float can[CANS];
            Can(record, can);
            Say(&l, SAY(SAY_LIFTS), (int)(can[CAN_LIFT] + 0.5f));
            Write(2.0f * unit, h - 2.5f * unit, &l, DIM);
        }
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
    }
}

/* food in the player's own bag: a double click eats it; its card waits a moment, or the second click would meet the card */
static DWORD BoxMouse(BYTE *box, BYTE *event, WORD what)
{
    __try
    {
        BYTE *window = BagOf(box), *who = window ? PTRAT(window, 0x160) : NULL;
        int at = I32AT(box, 0x6C) - 1;
        if (who && who == Mine() && (what & 1) && !(what & 2) && at >= 0 && at < I32AT(box, 0x158) && (what & 0xA000) && !(what & 0x4000))
        {
            DWORD id = ((DWORD(*)(DWORD))GAME(0x1056B0))(U32AT(PTRAT(box, 0x160), at * 0x18 + 0xC));
            const Food *food = FoodOf(id);
            if (food && (what & 0x8000))
            {
                ((void (*)(void))GAME(0x10EBA0))();
                ((void (*)(BYTE *, int))GAME(0x10FAF0))(box, at);
                box[0x21B] = 1;
                if (PTRAT(box, 0x1D0))
                    ((WindowFn)PTRAT(box, 0x1D0))(box);
                Eat(who, food);
                return 1;
            }
            if (food && I32AT(GAME(NOTE_TIMER), 0) < 1)
            {
                ((void (*)(DWORD, DWORD))GAME(0x10EC00))(id, U32AT(PTRAT(box, 0x160), at * 0x18 + 0x10));
                return 0;
            }
        }
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("body fault bag mouse");
        return 0;
    }
    return ((MouseFn)GAME(0x10EC70))(box, event, what);
}

/* what is dragged: +0 the control it comes from, +8 the one that takes it, +0x10 its picture */
static const Food *Dragged(BYTE *figure, BYTE *thing)
{
    BYTE *who = PTRAT(figure, 0x2E8);
    if (!who || who != Mine() || !thing || I32AT(thing, 0x10) <= 0)
        return NULL;
    return FoodOf(((DWORD(*)(DWORD))GAME(0x1056B0))(U32AT(thing, 0x10)));
}

static int FigureTakes(BYTE *figure, int kind)
{
    __try
    {
        if (kind == 0xFB01 && g_food_count > 0 && Dragged(figure, PTRAT(PTRAT(GAME(0x49A960), 0), 0x90)))
            return 1;
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
    }
    return ((TakesFn)GAME(0x134190))(figure, kind);
}

static __int64 FigureGets(BYTE *figure, BYTE *drag, int how)
{
    __try
    {
        BYTE *thing = PTRAT(drag, 0x20);
        const Food *food = how != (int)0x80000000 && g_food_count > 0 ? Dragged(figure, thing) : NULL;
        if (food)
        {
            BYTE *from = PTRAT(thing, 0);
            /* the one it was taken from lets it go for good: nobody has it now */
            PTRAT(thing, 8) = NULL;
            if (from)
                ((GetsFn)PTRAT(PTRAT(from, 0), 0xF0))(from, drag, how);
            Eat(PTRAT(figure, 0x2E8), food);
            return 0;
        }
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("body fault food");
        return 0;
    }
    return ((GetsFn)GAME(0x1370C0))(figure, drag, how);
}

/* the window is made and not shown yet: everything is counted for a unit of four pixels, the game makes it larger itself */
static void Arrange(BYTE *window)
{
    static BYTE rows[5][ROW];
    BYTE *figure = PTRAT(window, 0x158), *box = PTRAT(window, 0x168), *who = PTRAT(window, 0x160), *record = who ? PTRAT(who, 0x10A0) : NULL, *square;
    int wide, high;
    I32AT(window, 0x28) = 500;
    I32AT(window, 0x2C) += 18;
    ((WindowFn)GAME(0x2BCC0))(window);
    wide = I32AT(window, 0x44) - I32AT(window, 0x30);
    high = I32AT(window, 0x3C) - I32AT(window, 0x40);
    memcpy(rows, GAME(ROWS), 4 * ROW);
    I16AT(rows[0], 4) = 244;
    I16AT(rows[0], 6) = (short)((high - 57) / 4);
    I16AT(rows[1], 4) = 344;
    I16AT(rows[2], 4) = 244;
    I16AT(rows[2], 6) = (short)((high - 29) / 4);
    memset(rows[4], 0, ROW);
    I32AT(rows[4], 0) = 5;
    I16AT(rows[4], 4) = 4;
    I16AT(rows[4], 6) = (short)((high - 23) / 4);
    I16AT(rows[4], 8) = 220;
    PTRAT(rows[4], 0x10) = (BYTE *)SAY(SAY_TITLE);
    I32AT(rows[4], 0x18) = 0x3300;
    ((RowsFn)PTRAT(PTRAT(window, 0), 0xF8))(window, rows, Human(record) ? 4 : 3, 0);
    I32AT(figure, 0x28) = 228;
    I32AT(figure, 0x2C) = Human(record) ? 384 : high - 4;
    ((WindowFn)GAME(0x2BCC0))(figure);
    I32AT(box, 0x20) = 240;
    I32AT(box, 0x24) = 12;
    I32AT(box, 0x28) = wide - 240;
    I32AT(box, 0x2C) = high - 80;
    ((WindowFn)GAME(0x2BCC0))(box);
    if (record)
        Allow(box, record);
    if (!Human(record))
        return;
    square = ((ControlFn)GAME(0x292A20))(GAME(PICKER), 1, window);
    PTRAT(square, 0) = g_square;
    I32AT(square, 0x20) = 0;
    I32AT(square, 0x24) = 388;
    I32AT(square, 0x28) = 228;
    I32AT(square, 0x2C) = high - 388 - 30;
    ((WindowFn)GAME(0x2BCC0))(square);
}

/* in place of both calls that show the bag when the figure in it has been made */
static void OnFigure(BYTE *window, BYTE *made)
{
    __try
    {
        BYTE *who = PTRAT(window, 0x160);
        Arrange(window);
        if (made && who && who == Mine() && Human(PTRAT(who, 0x10A0)))
            Made(&g_figure, made, PTRAT(who, 0x10A0));
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("body fault bag");
    }
    ((FigureFn)GAME(0x139810))(window, made);
}

/* ------------------------------------------------------------------ what he can move with the mouse */

/* a thing the mouse would take if it were not so heavy (the game's own question, 0x11A590, without its weight) */
static char Heavy(BYTE *node)
{
    BYTE *body = PTRAT(node, 0x160);
    return (U32AT(node, 0xC) & 0x10) && (U32AT(node, 8) & 0x90000) == 0x10000 && body && (U32AT(body, 0xC) & 0x12000000) == 0x10000000 && !(U32AT(node, 0x204) & 0x2280) &&
           F32AT(body, 0x54) > 0;
}

static char Any(BYTE *node)
{
    return ((FilterFn)GAME(0x11A590))(node) || Heavy(node);
}

/* in place of the call that asks what is under the mouse when its button is pressed: the game looks through a thing too heavy for it — here he is told why he
   does not take it */
static char OnRay(void *view, float x, float y, BYTE *hit, FilterFn filter)
{
    /* what is hit: +0 the node, +8 the place, more after it — 0x38 bytes in the game's own caller, its number at +0x34 is given to the function */
    BYTE other[0x100];
    char yes;
    memset(other, 0, sizeof other);
    memcpy(other, hit, 0x38);
    yes = ((RayFn)GAME(0x8FB30))(view, x, y, hit, filter);
    __try
    {
        static ULONGLONG told;
        BYTE *who = Mine(), *what, *body;
        if (g_numbers && who && who == PTRAT(GAME(PLAYER), 0) && GetTickCount64() - told > 2000 && ((RayFn)GAME(0x8FB30))(view, x, y, other, Any) &&
            (what = PTRAT(other, 0)) != NULL && !((FilterFn)GAME(0x11A590))(what) && (body = PTRAT(what, 0x160)) != NULL)
        {
            float can[CANS], mass = 1 / F32AT(body, 0x54), dx = F32AT(body, 0x2C4) - F32AT(who, 0xAB4), dz = F32AT(body, 0x2CC) - F32AT(who, 0xABC);
            Can(PTRAT(who, 0x10A0), can);
            if (g_told)
                Log("body heavy %.0f kg of %.0f at %.0f %.0f", mass, can[CAN_LIFT], dx, dz);
            if (mass > can[CAN_LIFT] && dx * dx + dz * dz < 250 * 250.0f)
            {
                told = GetTickCount64();
                TellLater(SAY(SAY_HEAVY), (int)ceilf(mass), (int)(can[CAN_LIFT] + 0.5f));
            }
        }
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
    }
    return yes;
}

/* the mouse takes hold of something by a string: 0.5 — one who lies dead, 1 — a thing dragged over the ground, 0.003 — a door. A frail one drags the dead slower */
static void OnPull(BYTE *body, BYTE *to, const float *a, const float *b, float rest, float strength)
{
    __try
    {
        BYTE *who = Mine();
        if (g_numbers && strength == 0.5f && who && who == PTRAT(GAME(PLAYER), 0))
        {
            float can[CANS];
            Can(PTRAT(who, 0x10A0), can);
            strength *= can[CAN_STRENGTH] > 1.3f ? 1.3f : can[CAN_STRENGTH];
        }
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
    }
    ((LinkFn)GAME(0x8AC10))(body, to, a, b, rest, strength);
}

/* ------------------------------------------------------------------ the beginning */

int BodyBeginning(void) { return g_on && g_start; }

/* a new story: the record of its character is ready (eck_hero.c) */
void BodyBegins(BYTE *record)
{
    if (!g_on || !g_start || !Human(record))
        return;
    F32AT(record, 0x2C) = g_start_fat;
    F32AT(record, 0x30) = g_start_soft;
    Log("body begins fat %.2f soft %.2f", g_start_fat, g_start_soft);
}

static int Send(DWORD call, BYTE *to)
{
    BYTE *at = GAME(call);
    DWORD old;
    if (at[0] != 0xE8 || !VirtualProtect(at, 5, PAGE_EXECUTE_READWRITE, &old))
    {
        Log("body off call=%lX", call);
        return 0;
    }
    *(int *)(at + 1) = (int)(to - (at + 5));
    VirtualProtect(at, 5, old, &old);
    FlushInstructionCache(GetCurrentProcess(), at, 5);
    return 1;
}

static BYTE *Way(BYTE *page, int i, void *ours)
{
    BYTE *p = page + i * 16;
    p[0] = 0x48;
    p[1] = 0xB8;
    memcpy(p + 2, &ours, 8);
    p[10] = 0xFF;
    p[11] = 0xE0;
    return p;
}

/* one of the ways of a class of the game's; 0 — it is not where it should be */
static int Slot(DWORD class_, int slot, DWORD was, void *ours)
{
    void **at = (void **)(GAME(class_) + slot);
    DWORD old;
    if (*at != (void *)GAME(was) || !VirtualProtect(at, 8, PAGE_READWRITE, &old))
    {
        Log("body off slot=%lX", class_ + slot);
        return 0;
    }
    *at = ours;
    VirtualProtect(at, 8, old, &old);
    return 1;
}

/* the file is read before the hero's part begins: it asks what he begins as */
int BodyLoad(BYTE *image, const wchar_t *dir)
{
    if (!Load(dir) || !PlacesRight(image, Places, sizeof Places / sizeof Places[0], "body"))
        return 0;
    g_on = 1;
    return 1;
}

void BodyStart(void)
{
    BYTE *page;
    DWORD old;
    int i;
    if (!g_on)
        return;
    if ((page = NearPage()) == NULL)
    {
        Log("body off page=none");
        return;
    }
    Way(page, 0, (void *)OnFigure);
    Way(page, 1, (void *)OnPull);
    Way(page, 2, (void *)OnRay);
    VirtualProtect(page, 0x1000, PAGE_EXECUTE_READ, &old);
    if (g_bag)
    {
        memcpy(g_square, GAME(PICKER), sizeof g_square);
        PTRAT(g_square, 0x138) = (BYTE *)SquarePressed;
        PTRAT(g_square, 0x140) = (BYTE *)SquareLeft;
        PTRAT(g_square, 0x150) = (BYTE *)SquareKeys;
        PTRAT(g_square, 0x1A0) = (BYTE *)SquarePaint;
        PTRAT(g_square, 0x1C0) = (BYTE *)SquareMoved;
        for (i = 0; i < 2; i++)
            if (!Send(FigureCalls[i], page))
                return;
        if (!Slot(BOX, 0x1A0, 0x10B4C0, (void *)BoxPaint))
            return;
    }
    if (g_food_count > 0 && (!Slot(BOX, 0x138, 0x10EC70, (void *)BoxMouse) || !Slot(FIGURE, 0xE0, 0x134190, (void *)FigureTakes) || !Slot(FIGURE, 0xE8, 0x1370C0, (void *)FigureGets)))
        return;
    if (g_numbers)
    {
        if (!VirtualProtect(GAME(LIGHTEST), 8, PAGE_READWRITE, &old) || *(double *)GAME(LIGHTEST) != 0.08)
        {
            Log("body off weight");
            return;
        }
        for (i = 0; i < 4; i++)
            if (!Send(PullCalls[i], page + 16))
                return;
        if (!Send(RayCall, page + 32))
            return;
    }
    if (!QueuesReady())
    {
        Log("body off queues=none");
        return;
    }
    ((QueueFn)GAME(0x1A890))(GAME(SIM_QUEUE), Tick, NULL);
    Log("body on bag=%d grow=%d numbers=%d food=%d start=%d", g_bag, g_grow, g_numbers, g_food_count, g_start);
}
