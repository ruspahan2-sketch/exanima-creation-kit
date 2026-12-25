/*
 * The movements of a project's own in the game's window of skills — the key K, beside «Close Combat» (0.9.77, the user's point 76: «the abilities of close combat go into the button K»).
 *
 * The window is the game's (TSkillUI, 0x339508): six round plates with five slots each, painted by one function (0x226520), what is under the pointer said by another (0x225130). A panel of ours
 * stands beside the plate of «Close Combat»: the movements under headings that say what begins them, each in the slot the game draws where its skills stand in a row (TCompactSkillUI, 0x229660):
 * a round hole under a bar that fills as it is learned. The window's own ways are led through here and go on to the game's; nothing of them is changed for its six plates.
 *
 * - One that is not known is chosen by a click and is studied from then on, one at a time. The game gives the technique that is studied two points for every tick of the experience it spends
 *   (0x17BD30); the movement gets as many, whatever technique is studied and also when none is. 2500 points — he knows it (a technique takes 5000).
 * - One that is known is switched on and off by a click; where only one of a start may be on, it takes the other's place.
 * - What is known stands in the character's record among his powers (eck_abilities.c writes it); which is studied and which are on — in a part of the save of our own (eck_keep.c).
 *
 * The research: research/evidence/abilities_report.md, «The window K».
 */
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <math.h>
#include <stdio.h>
#include <string.h>
#include "eck_game.h"
#include "eck_keep.h"
#include "eck_skills.h"

#define WINDOW 0x5B22B0         /* the window of skills while it is open */
#define CLASS 0x339508          /* TSkillUI */
#define HERO 0x4F0890           /* the record of the player's character */
#define UNIT 0x2AD3F0           /* the unit of the game's windows, pixels */
#define THEME 0x5B2160          /* the look of the window that is being painted */
#define FONT_HEAD 0x49A8E0      /* the letters of a heading and those of a text: +0xC how high a letter is, +0x1C a line, +0x50 how wide each */
#define FONT_TEXT 0x49A8F0
#define FRAMES 0x2EBB68         /* skillgui.rfi: the lines of the slots */
#define FRAME_AT 0x2EBC80       /* …where the slot of a row of them is (12 by 14 units), the bar over it (12 by 2) */
#define BAR_AT 0x2EBCA0
#define USUAL 0x2EBBE0          /* the colours of the window: of its words and pictures, of what is under the pointer, of what has been learned */
#define UNDER 0x2EBBF0
#define DONE 0x2EBC10
#define CLOCK 0x4997C0          /* milliseconds, the game's windows count by them */
#define SOUNDS 0x4EEC90

/* of the window */
#define ANGLES 0x1B8            /* where round the middle its plates stand */
#define RECORD 0x170            /* whose skills it shows */
#define GROWN 0x178             /* how far it has opened, 0…1, and how clear it is */
#define CLEAR 0x17C
#define ASKED 0x180             /* the slot whose techniques are offered; the one that is to be forgotten; the one whose words are shown */
#define FORGETS 0x184
#define TOLD 0x190
#define STAGE 0x158             /* 1 — it opens, 2 — it closes */
#define OPENED 0x160            /* when it will have opened */
#define PLATES 0x1A8            /* how many plates, how far from the middle they stand (units), stretched so many times across */
#define FAR_ 0x1A0
#define ACROSS 0x1A4
#define KIND 0x1C0              /* 0 — the window of the key, 1, 2 — with four plates (the arena's people) */
#define PART 0x1C4              /* 1 — a part of another window */
#define GOING 0x11B             /* 1 — it is closed, the memory goes later */
#define HOVER 0x6C              /* what is under the pointer: the game's are skill * 0x100 + slot, ours begin with this */
#define OURS 0x20000

#define PLATE_COMBAT 1          /* the plate of «Close Combat» */

/* of a record: the experience that is not spent yet, the powers */
#define POOL 0xBC
#define POWERS 0x188
#define POWER_LIST 0x190
#define SHARE 0x4F0AE0          /* so much of it a tick of 0x17BD30 takes */
#define POINTS 2500             /* a movement: half of a technique (5000), there are twice as many of them */
#define WHOLE 4096              /* the progress of a power when it is learned */

#define MOST 32                 /* movements the panel shows */

#define I32AT(p, o) (*(int *)((BYTE *)(p) + (o)))

typedef struct { BYTE r, g, b, a; } Rgba;
typedef void (*FormFn)(BYTE *form);
typedef DWORD (*HitFn)(BYTE *form, int x, int y, BYTE **who, DWORD *cursor);
typedef DWORD (*ClickFn)(BYTE *form, BYTE *mouse, WORD how);
typedef __int64 (*PadFn)(BYTE *form, DWORD what, float how);
typedef DWORD (*NextFn)(BYTE *form, int *x, int *y, const float *way);
typedef void (*PlaceFn)(BYTE *form, DWORD what, int *x, int *y);
typedef int (*CanFn)(BYTE *form, DWORD slot);
typedef __int64 (*LearnFn)(BYTE *record);
typedef void (*PageFn)(BYTE *tree);
typedef void (*ModeFn)(int mode);
typedef void (*PointerFn)(void *p);
typedef void (*PairFn)(float a, float b);
typedef void (*PlainFn)(void);
typedef void (*ColourFn)(BYTE r, BYTE g, BYTE b, BYTE a);
typedef __int64 (*TextFn)(float x, float y, const char *text);
typedef void (*PlateFn)(float x, float y, float w, float h, float soft, float dark);
typedef void (*ToldFn)(BYTE *form, DWORD what);
typedef void (*SoundFn)(BYTE *player, DWORD sound, const float *at, float loud, float pitch, DWORD how);
typedef DWORD (*SoundOfFn)(const char *name);
typedef char (*NarratorFn)(const char *text, DWORD after);

static const Site Places[] = {
    {"Paint", 0x226520, 24, "53 57 56 41 54 48 8D A4 24 38 FF FF FF 66 0F 7F 74 24 50 66 44 0F 7F 44"},
    {"Hit", 0x225130, 24, "55 48 89 E5 48 8D 64 24 90 48 89 5D C0 48 89 7D C8 48 89 75 D0 48 89 CB"},
    {"Hover", 0x225490, 24, "53 48 8D 64 24 E0 31 DB 85 D2 7F 0A 83 79 6C 00 0F 8E F8 00 00 00 BB 03"},
    {"Click", 0x2241A0, 24, "53 57 56 41 54 41 55 48 8D 64 24 D0 48 89 CE 48 89 D7 66 45 89 C4 83 7E"},
    {"Pad", 0x224B90, 24, "53 57 56 41 54 41 55 48 8D 64 24 D0 48 89 CB 89 D6 0F 28 C2 31 FF 83 BB"},
    {"Next", 0x224630, 24, "53 57 56 41 54 41 55 41 56 41 57 48 8D A4 24 50 FF FF FF 66 0F 7F 74 24"},
    {"Place", 0x224570, 24, "53 57 56 41 54 48 8D 64 24 D8 48 89 CB 89 D6 4C 89 C7 4D 89 CC 85 F6 7E"},
    {"Can", 0x223E30, 24, "41 89 D0 45 31 D2 48 83 B9 70 01 00 00 00 0F 84 AC 00 00 00 44 89 C0 25"},
    {"Middle", 0x2257D0, 24, "53 57 56 41 54 41 55 48 8D 64 24 D0 48 89 CB 4C 89 C6 4C 89 CF 4C 63 63"},
    {"Told", 0x227610, 24, "53 57 56 48 8D A4 24 70 FF FF FF 66 0F 7F 74 24 60 66 44 0F 7F 44 24 70"},
    {"Forgets", 0x2270B0, 24, "53 48 8D A4 24 60 FF FF FF 66 0F 7F 74 24 50 66 44 0F 7F 44 24 60 66 44"},
    {"Offers", 0x227A70, 24, "53 57 56 41 54 48 8D A4 24 58 FF FF FF 66 0F 7F 74 24 60 66 44 0F 7F 44"},
    {"Learns", 0x17BD30, 24, "53 57 56 48 8D 64 24 D0 48 89 CB 8B 0D 9F F7 13 00 48 B8 4B 59 86 38 D6"},
    {"Page", 0x1DD9B0, 24, "53 57 56 48 83 B9 10 02 00 00 00 0F 84 45 01 00 00 0F 1F 00 31 D2 4C 8B"},
    {"Store", 0x1D88A0, 24, "53 57 56 41 54 48 8D 64 24 D8 48 89 CB 48 83 BB 10 02 00 00 00 0F 84 C9"},
    {"Plate", 0x215150, 24, "55 48 89 E5 48 8D A4 24 60 FF FF FF 66 0F 7F 75 80 66 44 0F 7F 45 90 66"},
    {"Font", 0x27080, 24, "48 8D 64 24 D8 48 89 C8 48 89 05 E1 35 47 00 48 8B 40 30 48 3B 05 66 45"},
    {"Text", 0x27180, 24, "53 57 56 41 54 48 8D 64 24 98 66 0F 7F 74 24 20 66 44 0F 7F 44 24 30 66"},
    {"Begins", 0x1F9840, 24, "C7 05 66 54 39 00 00 00 00 00 48 8B 05 FF 54 3B 00 48 89 05 08 55 3B 00"},
    {"PictureAt", 0x1F9A20, 24, "8B 15 8A 52 39 00 48 8D 05 C3 11 38 00 F3 0F 11 04 D0 8B 05 78 52 39 00"},
    {"PointAt", 0x1F98E0, 24, "F3 0F 58 05 78 54 3B 00 F3 0F 59 05 80 54 3B 00 8B 05 BA 53 39 00 48 6B"},
    {"Colour", 0x1F9AD0, 24, "88 0D BA 52 3B 00 88 15 B5 52 3B 00 44 88 05 AF 52 3B 00 44 88 0D A9 52"},
    {"Done", 0x1F9B50, 24, "53 48 8D 64 24 E0 8B 1D 54 51 39 00 C1 EB 02 83 FB 01 0F 8C 1C 01 00 00"},
    {"Picture", 0x214310, 24, "53 48 8D 64 24 E0 48 89 C8 48 3B 05 E0 72 28 00 0F 84 7A 00 00 00 66 90"},
    {"Mode", 0x2143B0, 24, "48 8D 64 24 D8 89 C8 3B 05 F3 DD 39 00 0F 84 09 01 00 00 90 89 05 E6 DD"},
    {"Sound", 0xCD130, 24, "55 48 89 E5 48 8D 64 24 90 48 89 5D B0 48 89 7D B8 48 89 75 C0 4C 89 65"},
    {"SoundOf", 0xCC810, 24, "55 48 89 E5 48 8D 64 24 A0 48 89 4D F8 C7 45 F4 00 00 00 00 48 8D 45 D0"},
    {"Again", 0x2A350, 18, "48 89 C8 8B 88 90 01 00 00 09 CA 89 90 90 01 00 00 C3"},
    {"Narrator", 0x1C2D60, 24, "53 48 8D 64 24 E0 48 89 CB 8B 05 C1 72 3A 00 83 E8 01 85 C0 0F 8C 66 00"},
};

/* ------------------------------------------------------------------ the words */

enum { SAY_TITLE, SAY_NEW, SAY_NEW_NOW, SAY_BEGUN, SAY_BEGUN_NOW, SAY_STUDY, SAY_ON, SAY_ASIDE, SAY_ASIDE_ONE, SAY_NOTHING, SAY_LEARNED, SAY_LEARNED_ONE, SAYS };
/* (in the game's letters a sign after «%» runs into it: a space or nothing stands there) */
static const struct { const wchar_t *russian; const char *english; } Words[SAYS] = {
    {L"Приёмы", "Moves"},
    {L"Не изучен. Щелчок: изучать.", "Not learned. Click to study it."},
    {L"Не изучен. Щелчок: изучать его, а «%s» оставить на потом.", "Not learned. Click to study it and leave \"%s\" for later."},
    {L"%d%% изучено. Щелчок: продолжить.", "%d%% learned. Click to go on with it."},
    {L"%d%% изучено. Щелчок: продолжить, а «%s» оставить на потом.", "%d%% learned. Click to go on with it and leave \"%s\" for later."},
    {L"Изучается: %d%%", "Being learned: %d%%"},
    {L"Включён. Щелчок: отложить.", "On. Click to put it aside."},
    {L"Отложен. Щелчок: включить.", "Put aside. Click to turn it on."},
    {L"Отложен. Щелчок: включить вместо «%s».", "Put aside. Click to use it instead of \"%s\"."},
    {L"Сейчас ничего не изучается. Щёлкните серый приём, чтобы начать.", "Nothing is being studied now. Click a grey move to begin."},
    {L"Изучен приём «%s».", "You have learned the move \"%s\"."},
    {L"Изучен приём «%s». Сейчас включён «%s»: выбрать можно в навыках.", "You have learned the move \"%s\". \"%s\" is the one you use now: choose among the skills."},
};
C_ASSERT(sizeof L"ё" == 2 * sizeof(wchar_t));      /* (the sources are UTF-8: build.bat says so to the compiler) */
static char g_say[SAYS][160];

static const char *Say(int i)
{
    return WordsRussian() ? g_say[i] : Words[i].english;
}

/* a text in a buffer as the game's language keeps it */
typedef struct { WORD page, size; DWORD rest; __int64 owners, length; char text[512]; } Line;

static void Put(Line *l, const char *s, int n)
{
    n = min(n, (int)sizeof l->text - 1);
    memcpy(l->text, s, n);
    l->text[n] = 0;
    l->page = 0;
    l->size = 1;
    l->rest = 0;
    l->owners = -1;
    l->length = n;
}

static double Milliseconds(void)
{
    LARGE_INTEGER t, second;
    QueryPerformanceCounter(&t);
    QueryPerformanceFrequency(&second);
    return t.QuadPart * 1000.0 / second.QuadPart;
}

static int Wide(const BYTE *font, const char *s, int n)
{
    int w = 0, i;
    for (i = 0; i < n; i++)
        w += *(const short *)(font + 0x50 + (BYTE)s[i] * 2);
    return w;
}

/* ------------------------------------------------------------------ what is studied and what is on */

/* what the player has said of a movement: nobody has touched it, he uses it, he has put it aside */
enum { NOT_SAID, SAID_ON, SAID_ASIDE };
#define MOST_KEPT 128
static struct { DWORD identity; LONG said; } g_kept[MOST_KEPT];
static volatile LONG g_kept_count;
static volatile DWORD g_study;      /* the one that is studied, 0 — none */
static float g_points;              /* …and how far, of POINTS */
/* the list of the powers grows in the thread that draws (a click) and is looked through before the steps of the world, where the points come: one after the other */
static CRITICAL_SECTION g_lock;

static int SameKey(DWORD a, DWORD b)
{
    return (a & 0xFFFF) == (b & 0xFFFF);
}

static LONG SaidOf(DWORD identity)
{
    int i;
    for (i = 0; i < g_kept_count; i++)
        if (SameKey(g_kept[i].identity, identity))
            return g_kept[i].said;
    return NOT_SAID;
}

static void SayOf(DWORD identity, LONG said)
{
    int i;
    for (i = 0; i < g_kept_count && !SameKey(g_kept[i].identity, identity); i++)
        ;
    if (i == MOST_KEPT)
        return;
    g_kept[i].identity = identity;
    g_kept[i].said = said;
    if (i == g_kept_count)
        InterlockedIncrement(&g_kept_count);
}

static const SkillMove *MoveOf(DWORD identity)
{
    const SkillMove *list = NULL;
    int n = SkillMoves(&list), i;
    for (i = 0; i < n; i++)
        if (SameKey(list[i].identity, identity))
            return &list[i];
    return NULL;
}

static int IsHero(BYTE *who)
{
    BYTE *record = who ? PTRAT(who, 0x10A0) : NULL;
    return record && record == PTRAT(GAME(HERO), 0);
}

/* the one of a start of which only one may be on that the player uses now; NULL — none: the one he has said, else the first he knows and has not put aside */
static const SkillMove *TheOne(BYTE *who, int start)
{
    const SkillMove *list = NULL, *first = NULL;
    int n = SkillMoves(&list), i, progress;
    for (i = 0; i < n; i++)
    {
        LONG said;
        if (list[i].start != start || !list[i].only || (said = SaidOf(list[i].identity)) == SAID_ASIDE || MoveKnown(who, list[i].identity, &progress) != 2)
            continue;
        if (said == SAID_ON)
            return &list[i];
        if (!first)
            first = &list[i];
    }
    return first;
}

int MoveOn(BYTE *who, DWORD identity)
{
    const SkillMove *move;
    int progress;
    if (!who || MoveKnown(who, identity, &progress) != 2)
        return 0;
    if (!IsHero(who))
        return 1;
    move = MoveOf(identity);
    if (move && move->only)
        return TheOne(who, move->start) == move;
    return SaidOf(identity) != SAID_ASIDE;
}

/* the player's character has learned another: of those of which only one may be on it waits when there is one already */
static const SkillMove *Settle(BYTE *who, const SkillMove *move)
{
    const SkillMove *one;
    SayOf(move->identity, SAID_ASIDE);
    one = move->only ? TheOne(who, move->start) : NULL;
    SayOf(one ? one->identity : move->identity, SAID_ON);
    return one;
}

/* ------------------------------------------------------------------ learning: before the steps of the world */

static LearnFn g_learn;
static PageFn g_page, g_store;

static char Tell(void *data)
{
    __try
    {
        ((NarratorFn)GAME(0x1C2D60))((const char *)data, 0);
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
    }
    return 0;
}

/* what is learned while the window is open is seen in it */
static char Again(void *data)
{
    BYTE *form = PTRAT(GAME(WINDOW), 0);
    (void)data;
    if (form && !form[GOING] && PTRAT(form, 0x128))
        ((void (*)(BYTE *, DWORD))GAME(0x2A350))(PTRAT(form, 0x128), 0x23);
    return 0;
}

/* in the game's own line of words; it keeps it as long as it shows it, so this one stays (as many as there are movements to learn) */
static void TellLater(const char *format, const char *a, const char *b)
{
    char text[300], *s;
    int n = _snprintf_s(text, sizeof text, _TRUNCATE, format, a, b);
    if (n < 0)
        n = (int)strlen(text);
    if (n > 0 && (s = GameString(text, n)) != NULL)
        ((QueueFn)GAME(0x1A890))(GAME(MAIN_QUEUE), Tell, s);
}

static volatile LONG g_ready;       /* the window shows them */

int SkillsIdle(BYTE *who)
{
    const SkillMove *list = NULL;
    int n = SkillMoves(&list), i, progress;
    if (!g_ready || g_study || !IsHero(who))
        return 0;
    for (i = 0; i < n; i++)
        if (MoveKnown(who, list[i].identity, &progress) != 2)
            return 1;
    return 0;
}

/* The movement that is studied gets what the game gives a technique: two points a tick. How many ticks there were says the experience it has spent */
static void Study(BYTE *record, DWORD before)
{
    BYTE *who = PTRAT(GAME(PLAYER), 0);
    const SkillMove *move, *one;
    DWORD identity = g_study;
    int share = I32AT(GAME(SHARE), 0), ticks, progress = 0;
    if (!identity || share < 1 || before <= U32AT(record, POOL) || !IsHero(who) || PTRAT(who, 0x10A0) != record || (move = MoveOf(identity)) == NULL)
        return;
    ticks = (int)((before - U32AT(record, POOL)) / share);
    if (ticks < 1)
        return;
    if (MoveKnown(who, identity, &progress) == 2)
    {
        g_study = 0;
        return;
    }
    g_points += ticks * 2;
    if (g_points < POINTS)
    {
        int now = min(WHOLE - 1, (int)(g_points * WHOLE / POINTS));
        if (now != progress)
            MoveLearn(who, identity, now);
        if (now / 41 != progress / 41 && PTRAT(GAME(WINDOW), 0))
            ((QueueFn)GAME(0x1A890))(GAME(MAIN_QUEUE), Again, NULL);
        return;
    }
    MoveLearn(who, identity, WHOLE);
    if (PTRAT(GAME(WINDOW), 0))
        ((QueueFn)GAME(0x1A890))(GAME(MAIN_QUEUE), Again, NULL);
    g_study = 0;
    g_points = 0;
    one = Settle(who, move);
    Log("skills learned %X%s", identity, one ? " aside" : "");
    TellLater(Say(one ? SAY_LEARNED_ONE : SAY_LEARNED), move->name, one ? one->name : "");
}

/* A movement stands in the list of the powers, and the game would teach the first of it that is marked as studied: the marks of ours are taken off while it does */
static __int64 OnLearn(BYTE *record)
{
    BYTE *list = NULL;
    const SkillMove *moves = NULL;
    DWORD marked[8], before = 0;
    int n = 0, count, i, k, marks = 0;
    __int64 done;
    EnterCriticalSection(&g_lock);
    __try
    {
        before = U32AT(record, POOL);
        list = PTRAT(record, POWER_LIST);
        n = min(I32AT(record, POWERS), 1024);
        count = SkillMoves(&moves);
        for (i = 0; list && i < n && marks < 8; i++)
            if (U32AT(list, i * 16 + 4) & 0x2000)
                for (k = 0; k < count; k++)
                    if (SameKey(moves[k].identity, U32AT(list, i * 16)))
                    {
                        U32AT(list, i * 16 + 4) &= ~0x2000u;
                        marked[marks++] = i;
                        break;
                    }
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("skills fault %s", "learns");
    }
    done = g_learn(record);
    __try
    {
        for (i = 0; i < marks; i++)
            U32AT(PTRAT(record, POWER_LIST), marked[i] * 16 + 4) |= 0x2000;
        Study(record, before);
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("skills fault %s", "study");
    }
    LeaveCriticalSection(&g_lock);
    return done;
}

/* The tree of the powers (the key P) keeps a domain of the record as it shows it: when a page of it is opened whatever it has no picture for is thrown out (0x1DD9B0), and when the page is left all of
   the domain is written anew (0x1D88A0). The movements are not in the tree any more: meanwhile they are put under a number of no page */
#define NO_PAGE 0x7E00FF00u
#define MOST_AWAY 64

static int Away(BYTE *record, DWORD *keys)
{
    const SkillMove *moves = NULL;
    int count, i, k, n = 0;
    __try
    {
        BYTE *list = record ? PTRAT(record, POWER_LIST) : NULL;
        count = SkillMoves(&moves);
        for (i = 0; list && i < min(I32AT(record, POWERS), 1024) && n < MOST_AWAY; i++)
            for (k = 0; k < count; k++)
                if (SameKey(moves[k].identity, U32AT(list, i * 16)))
                {
                    keys[n] = U32AT(list, i * 16);
                    U32AT(list, i * 16) = NO_PAGE | n++;
                    break;
                }
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("skills fault %s", "away");
    }
    return n;
}

static void Back(BYTE *record, const DWORD *keys, int n)
{
    int i;
    __try
    {
        BYTE *list = record ? PTRAT(record, POWER_LIST) : NULL;
        for (i = 0; list && i < min(I32AT(record, POWERS), 1024); i++)
            if ((U32AT(list, i * 16) & 0xFFFFFF00u) == NO_PAGE && (int)(U32AT(list, i * 16) & 0xFF) < n)
                U32AT(list, i * 16) = keys[U32AT(list, i * 16) & 0xFF];
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("skills fault %s", "back");
    }
}

static void OnPage(BYTE *tree)
{
    BYTE *record = PTRAT(tree, 0x210);
    DWORD keys[MOST_AWAY];
    int n;
    EnterCriticalSection(&g_lock);
    n = Away(record, keys);
    g_page(tree);
    Back(record, keys, n);
    LeaveCriticalSection(&g_lock);
}

static void OnStore(BYTE *tree)
{
    BYTE *record = PTRAT(tree, 0x210);
    DWORD keys[MOST_AWAY];
    int n;
    EnterCriticalSection(&g_lock);
    n = Away(record, keys);
    g_store(tree);
    Back(record, keys, n);
    LeaveCriticalSection(&g_lock);
}

/* ------------------------------------------------------------------ the pictures: the thread that draws */

static BYTE *g_icons;               /* eck_moves.bin: "EMV1", how many, how wide, then the pictures, rows from the top */
static int g_icon_count, g_icon_side;

static void LoadIcons(const wchar_t *dir)
{
    wchar_t path[MAX_PATH];
    HANDLE f;
    DWORD size, got = 0, head[3];
    _snwprintf_s(path, MAX_PATH, _TRUNCATE, L"%s\\eck_moves.bin", dir);
    f = CreateFileW(path, GENERIC_READ, FILE_SHARE_READ, NULL, OPEN_EXISTING, 0, NULL);
    if (f == INVALID_HANDLE_VALUE)
        return;
    size = GetFileSize(f, NULL);
    if (size > 12 && size < 64u << 20 && ReadFile(f, head, 12, &got, NULL) && got == 12 && !memcmp(head, "EMV1", 4) && head[1] && head[1] <= 256 && head[2] >= 16 && head[2] <= 512 &&
        (unsigned __int64)head[1] * head[2] * head[2] * 4 + 12 <= size)
    {
        size = head[1] * head[2] * head[2] * 4;
        g_icons = (BYTE *)HeapAlloc(GetProcessHeap(), 0, size);
        if (g_icons && ReadFile(f, g_icons, size, &got, NULL) && got == size)
        {
            g_icon_count = (int)head[1];
            g_icon_side = (int)head[2];
        }
    }
    CloseHandle(f);
}

#define GL_UNPACK_ROW_LENGTH_ 0x0CF2
#define GL_UNPACK_ALIGNMENT_ 0x0CF5
#define GL_PIXEL_UNPACK_BUFFER_BINDING_ 0x88EF
#define GL_TEXTURE_2D_ 0x0DE1
#define GL_RGBA_ 0x1908
#define GL_BYTES_ 0x1401

static struct
{
    void(WINAPI *integers)(unsigned what, int *to);
    void(WINAPI *store)(unsigned what, int value);
    void(WINAPI *names)(int n, unsigned *names);
    void(WINAPI *image)(unsigned target, int level, int inner, int w, int h, int border, unsigned format, unsigned type, const void *from);
    void(WINAPI *parameter)(unsigned target, unsigned what, int value);
    unsigned(WINAPI *error)(void);
} g_gl;

static int Gl(void)
{
    HMODULE m = GetModuleHandleW(L"opengl32.dll");
    if (g_gl.error)
        return 1;
    if (!m)
        return 0;
    *(PROC *)&g_gl.integers = GetProcAddress(m, "glGetIntegerv");
    *(PROC *)&g_gl.store = GetProcAddress(m, "glPixelStorei");
    *(PROC *)&g_gl.names = GetProcAddress(m, "glGenTextures");
    *(PROC *)&g_gl.image = GetProcAddress(m, "glTexImage2D");
    *(PROC *)&g_gl.parameter = GetProcAddress(m, "glTexParameteri");
    if (g_gl.integers && g_gl.store && g_gl.names && g_gl.image && g_gl.parameter)
        *(PROC *)&g_gl.error = GetProcAddress(m, "glGetError");
    return g_gl.error != NULL;
}

/* All pictures in one of OpenGL's, as large as they are shown: in colour, and under them grey — of what he does not know. The game's drawing takes it as one of its own by a record like theirs
   (eck_slots.c, Sheet) */
static BYTE g_sheet[0x100];
static int g_sheet_side;            /* pixels of a picture; 0 — there is none, below 0 — there will be none */

/* a picture as large as it is shown, round: the colours by what is seen of them */
static void Small(const BYTE *from, int have, BYTE *to, int side, int row, int grey)
{
    int x, y, i, j;
    float step = (float)have / side, middle = side / 2.0f;
    for (y = 0; y < side; y++)
        for (x = 0; x < side; x++)
        {
            float x0 = x * step, x1 = (x + 1) * step, y0 = y * step, y1 = (y + 1) * step, sum[4] = {0, 0, 0, 0}, n = 0, dx = x + 0.5f - middle, dy = y + 0.5f - middle;
            float edge = middle - sqrtf(dx * dx + dy * dy) + 0.25f;
            BYTE *p = to + (y * row + x) * 4;
            for (j = (int)y0; j < have && j < y1; j++)
                for (i = (int)x0; i < have && i < x1; i++)
                {
                    const BYTE *c = from + (j * have + i) * 4;
                    float part = (min(j + 1.0f, y1) - max((float)j, y0)) * (min(i + 1.0f, x1) - max((float)i, x0)), a = part * c[3];
                    if (part <= 0)
                        continue;
                    sum[0] += a * c[0], sum[1] += a * c[1], sum[2] += a * c[2], sum[3] += a, n += part;
                }
            memset(p, 0, 4);
            if (sum[3] <= 0 || edge <= 0)
                continue;
            for (i = 0; i < 3; i++)
                p[i] = (BYTE)min(255.0f, sum[i] / sum[3] + 0.5f);
            p[3] = (BYTE)min(255.0f, sum[3] / n * min(edge, 1) + 0.5f);
            if (grey)
                p[0] = p[1] = p[2] = (BYTE)((p[0] * 77 + p[1] * 150 + p[2] * 29) >> 8);
        }
}

static int Sheet(int side)
{
    int buffer = 0, align = 4, row = 0, cell = side + 2, w = g_icon_count * cell, h = cell * 2, i;
    unsigned name = 0;
    BYTE *all;
    double begun = Milliseconds();
    if (g_sheet_side == side)
        return 1;
    if (g_sheet_side < 0 || !g_icon_count || side < 8 || side > 512 || w > 16384 || !Gl())
        return 0;
    g_gl.integers(GL_PIXEL_UNPACK_BUFFER_BINDING_, &buffer);
    if (buffer || (all = (BYTE *)HeapAlloc(GetProcessHeap(), HEAP_ZERO_MEMORY, (SIZE_T)w * h * 4)) == NULL)
        return 0;
    /* (a pixel of nothing round each, so that they do not run into one another) */
    for (i = 0; i < g_icon_count * 2; i++)
        Small(g_icons + (SIZE_T)(i % g_icon_count) * g_icon_side * g_icon_side * 4, g_icon_side, all + ((SIZE_T)(i / g_icon_count * cell + 1) * w + i % g_icon_count * cell + 1) * 4, side, w,
              i >= g_icon_count);
    if (!U32AT(g_sheet, 0x58))
    {
        g_gl.names(1, &name);
        U32AT(g_sheet, 0x18) = 0x200;
        U32AT(g_sheet, 0x30) = 0xC000;
        U32AT(g_sheet, 0x40) = GL_TEXTURE_2D_;
        U32AT(g_sheet, 0x58) = name;
    }
    *(WORD *)(g_sheet + 0x28) = (WORD)w;
    *(WORD *)(g_sheet + 0x2A) = (WORD)h;
    for (i = 0; i < 32 && g_gl.error(); i++)
        ;
    /* (the game binds it, so that it knows what is bound) */
    ((PointerFn)GAME(0x214310))(NULL);
    ((PointerFn)GAME(0x214310))(g_sheet);
    g_gl.integers(GL_UNPACK_ALIGNMENT_, &align);
    g_gl.integers(GL_UNPACK_ROW_LENGTH_, &row);
    g_gl.store(GL_UNPACK_ALIGNMENT_, 1);
    g_gl.store(GL_UNPACK_ROW_LENGTH_, 0);
    g_gl.parameter(GL_TEXTURE_2D_, 0x2801, 0x2601);     /* linear, no smaller ones, the edge goes on */
    g_gl.parameter(GL_TEXTURE_2D_, 0x2800, 0x2601);
    g_gl.parameter(GL_TEXTURE_2D_, 0x2802, 0x812F);
    g_gl.parameter(GL_TEXTURE_2D_, 0x2803, 0x812F);
    g_gl.parameter(GL_TEXTURE_2D_, 0x813D, 0);
    g_gl.image(GL_TEXTURE_2D_, 0, 0x8058, w, h, 0, GL_RGBA_, GL_BYTES_, all);
    g_gl.store(GL_UNPACK_ALIGNMENT_, align);
    g_gl.store(GL_UNPACK_ROW_LENGTH_, row);
    HeapFree(GetProcessHeap(), 0, all);
    i = (int)g_gl.error();
    Log("skills pictures %d of %d pixels in %.1f ms error=%X", g_icon_count, side, Milliseconds() - begun, i);
    g_sheet_side = i ? -1 : side;
    return !i;
}

/* ------------------------------------------------------------------ the panel: where everything stands */

typedef struct { float x, y; } Spot;
typedef struct { int first, count, words; float x, y, wide; } Group;

static struct
{
    BYTE *form;                 /* the window it was made for, and when that one opened */
    DWORD opened;
    int w, h, unit, count, groups;
    const SkillMove *moves;
    BYTE *who;
    float side;                 /* the unit of its slots, pixels: the game's, or less where there is little room */
    float x, y, wide, high;     /* the whole of it on the screen */
    float title;                /* the upper edge of the title's letters */
    Spot spots[MOST];           /* the left upper corner of each slot */
    Group group[MOST];
    DWORD under, since;         /* the one whose words are shown, since when */
    float covered;              /* 0…1: something of the game's lies over it, and it is seen that much less */
    DWORD looked;
} g_panel;

#define SLOT_WIDE 12            /* units: a slot of a row; they stand so far apart; how high it is; the middle of its hole and how wide a picture in it is */
#define SLOT_STEP 11
#define SLOT_HIGH 14
#define HOLE_X 6.0f
#define HOLE_Y 8.6f
#define HOLE 9.0f
#define PLATE_FAR 28.5f         /* the plates of the window keep others so far from their middles */
#define EDGE 2.0f               /* …and the screen from its edges */

/* the middle of a plate of the window when it is wholly open, as the game counts it (0x2257D0) */
static void Plate(BYTE *form, int skill, float *x, float *y)
{
    const int *angles = (const int *)PTRAT(form, ANGLES);
    float unit = (float)I32AT(GAME(UNIT), 0), turn = (angles[skill - 1] + 1 - 3.5f) * 6.283185f / I32AT(form, PLATES), far_ = I32AT(form, FAR_) * unit;
    *x = I32AT(form, 0x28) / 2 + floorf(far_ * sinf(turn) * F32AT(form, ACROSS) + 0.5f);
    *y = I32AT(form, 0x2C) / 2 - 3 * unit + floorf(far_ * cosf(turn) + 0.5f);
}

/* whether a rectangle lies over nothing of the window's and within the screen */
static int Free(BYTE *form, const Spot *plates, int n, float x0, float y0, float x1, float y1)
{
    float unit = (float)g_panel.unit;
    int i;
    if (x0 < EDGE * unit || y0 < EDGE * unit || x1 > I32AT(form, 0x28) - EDGE * unit || y1 > I32AT(form, 0x2C) - EDGE * unit)
        return 0;
    for (i = 0; i < n; i++)
    {
        float dx = plates[i].x < x0 ? x0 - plates[i].x : plates[i].x > x1 ? plates[i].x - x1 : 0, dy = plates[i].y < y0 ? y0 - plates[i].y : plates[i].y > y1 ? plates[i].y - y1 : 0;
        if (dx * dx + dy * dy < PLATE_FAR * unit * PLATE_FAR * unit)
            return 0;
    }
    return 1;
}

#define GROUP_GAP 4.0f          /* units between two groups of a row, between the rows, round everything */
#define ROW_GAP 1.5f
#define ROUND_ 3.0f

/* the groups in so many rows, as narrow as they can be; how wide and how high the whole is */
static int Rows(int rows, float side, int line, int head, float *wide, float *high, int put, float left, float top)
{
    float unit = (float)g_panel.unit, best = 0;
    int i, j, k, need;
    for (i = 0; i < g_panel.groups; i++)
        g_panel.group[i].wide = max((float)g_panel.group[i].words, (SLOT_STEP * (g_panel.group[i].count - 1) + SLOT_WIDE) * side);
    /* the least width with which one after another they need no more rows */
    for (i = 0; i < g_panel.groups; i++)
    {
        float w = 0;
        for (j = i; j < g_panel.groups; j++)
        {
            float at = 0;
            w += g_panel.group[j].wide + (j > i ? GROUP_GAP * unit : 0);
            for (k = 0, need = 1; k < g_panel.groups; k++)
            {
                if (g_panel.group[k].wide > w + 0.5f)
                    need = MOST + 1;
                if (at > 0 && at + GROUP_GAP * unit + g_panel.group[k].wide > w + 0.5f)
                    need++, at = 0;
                at += (at > 0 ? GROUP_GAP * unit : 0) + g_panel.group[k].wide;
            }
            if (need == rows && (best == 0 || w < best))
                best = w;
        }
    }
    if (best == 0)
        return 0;
    best = max(best, (float)Wide(PTRAT(GAME(FONT_HEAD), 0), Say(SAY_TITLE), (int)strlen(Say(SAY_TITLE))));
    *wide = best + 2 * ROUND_ * unit;
    *high = 2 * ROUND_ * unit + head + rows * (line + 0.5f * unit + SLOT_HIGH * side) + (rows - 1) * ROW_GAP * unit + 1.0f * unit;
    if (put)
    {
        float y = top + ROUND_ * unit + head + 1.0f * unit;
        g_panel.title = top + ROUND_ * unit;
        for (i = 0; i < g_panel.groups; i = j)
        {
            float w = 0, x;
            for (j = i; j < g_panel.groups && (j == i || w + GROUP_GAP * unit + g_panel.group[j].wide <= best + 0.5f); j++)
                w += (j > i ? GROUP_GAP * unit : 0) + g_panel.group[j].wide;
            x = left + (*wide - w) / 2;
            for (k = i; k < j; k++)
            {
                Group *g = &g_panel.group[k];
                float slots = (SLOT_STEP * (g->count - 1) + SLOT_WIDE) * side;
                int m;
                g->x = x;
                g->y = y;
                for (m = 0; m < g->count; m++)
                {
                    g_panel.spots[g->first + m].x = floorf(x + (g->wide - slots) / 2 + SLOT_STEP * side * m + 0.5f);
                    g_panel.spots[g->first + m].y = floorf(y + line + 0.5f * unit + 0.5f);
                }
                x += g->wide + GROUP_GAP * unit;
            }
            y += line + 0.5f * unit + SLOT_HIGH * side + ROW_GAP * unit;
        }
    }
    return 1;
}

/* Beside «Close Combat», as near to it as there is room, with the slots of the game's size where they can be: a twentieth less of it is worth three units of nearness; and rather a sheet than a line */
#define SMALLER 60.0f
#define SHEET 1.75f
static int Arrange(BYTE *form)
{
    BYTE *text = PTRAT(GAME(FONT_TEXT), 0), *title = PTRAT(GAME(FONT_HEAD), 0);
    int unit = I32AT(GAME(UNIT), 0), n = min(I32AT(form, PLATES), 6), i, rows, line, head, best_rows = 0;
    float size, wide, high, cx, cy, best = 1e9f, best_size = 1, bx = 0, by = 0;
    Spot plates[6];
    if (!text || !title || unit < 1 || n < 1)
        return 0;
    g_panel.unit = unit;
    line = I32AT(text, 0x1C);
    head = I32AT(title, 0x1C);
    for (i = 0; i < n; i++)
        Plate(form, i + 1, &plates[i].x, &plates[i].y);
    cx = plates[PLATE_COMBAT - 1].x;
    cy = plates[PLATE_COMBAT - 1].y;
    g_panel.groups = 0;
    for (i = 0; i < g_panel.count; i++)
    {
        Group *g = &g_panel.group[g_panel.groups];
        if (i && g_panel.moves[i].start == g_panel.moves[i - 1].start)
            g[-1].count++;
        else
        {
            const char *key = g_panel.moves[i].key ? g_panel.moves[i].key : "";
            g->first = i;
            g->count = 1;
            g->words = Wide(text, key, (int)strlen(key));
            g_panel.groups++;
        }
    }
    for (size = 1; size > 0.55f && (1 - size) * SMALLER * unit < best; size -= 0.05f)
        for (rows = 1; rows <= g_panel.groups; rows++)
        {
            float x, y, worse;
            if (!Rows(rows, unit * size, line, head, &wide, &high, 0, 0, 0))
                continue;
            worse = ((1 - size) * SMALLER + fabsf(wide / high - SHEET)) * unit;
            for (x = cx - PLATE_FAR * unit - wide; x >= EDGE * unit; x -= unit)
                for (y = EDGE * unit; y + high <= I32AT(form, 0x2C) - EDGE * unit; y += unit)
                {
                    float cost = fabsf(y + high / 2 - cy) + (cx - PLATE_FAR * unit - wide - x) + worse;
                    if (cost < best && Free(form, plates, n, x, y, x + wide, y + high))
                        best = cost, best_size = size, best_rows = rows, bx = x, by = y;
                }
        }
    if (!best_rows)
        return 0;
    g_panel.side = unit * best_size;
    g_panel.x = floorf(bx);
    g_panel.y = floorf(by);
    Rows(best_rows, unit * best_size, line, head, &wide, &high, 1, g_panel.x, g_panel.y);
    g_panel.wide = floorf(wide);
    g_panel.high = floorf(high);
    return 1;
}

static BYTE *Whose(BYTE *form)
{
    BYTE *record = PTRAT(form, RECORD), *who = PTRAT(GAME(PLAYER), 0), *own = PTRAT(GAME(POSSESSED), 0);
    if (!record || record != PTRAT(GAME(HERO), 0))
        return NULL;
    if (who && PTRAT(who, 0x10A0) == record)
        return who;
    return own && PTRAT(own, 0x10A0) == record ? own : NULL;
}

/* 1 — this is the window of the key K, and the panel stands in it */
static int Ready(BYTE *form)
{
    const SkillMove *moves = NULL;
    int count;
    double begun;
    if (form != PTRAT(GAME(WINDOW), 0) || I32AT(form, KIND) != 0 || I32AT(form, PART) != 0 || I32AT(form, PLATES) != 6 || form[GOING])
        return 0;
    count = min(SkillMoves(&moves), MOST);
    if (g_panel.form == form && g_panel.opened == U32AT(form, OPENED) && g_panel.moves == moves && g_panel.count == count && g_panel.w == I32AT(form, 0x28) && g_panel.h == I32AT(form, 0x2C) &&
        g_panel.unit == I32AT(GAME(UNIT), 0))
        /* (he may be another body by now: a save opened, another level) */
        return g_panel.groups > 0 && (g_panel.who = Whose(form)) != NULL;
    begun = Milliseconds();
    memset(&g_panel, 0, sizeof g_panel);
    g_panel.form = form;
    g_panel.opened = U32AT(form, OPENED);
    g_panel.w = I32AT(form, 0x28);
    g_panel.h = I32AT(form, 0x2C);
    g_panel.moves = moves;
    g_panel.count = max(count, 0);
    g_panel.who = Whose(form);
    if (count < 1 || !g_panel.who || !Arrange(form))
    {
        g_panel.unit = I32AT(GAME(UNIT), 0);
        g_panel.groups = 0;
        if (count > 0)
            Log("skills window without the panel: %s", g_panel.who ? "no room" : "not the player's");
        return 0;
    }
    Log("skills window %dx%d unit=%d moves=%d groups=%d slots=%.2f at %.0f %.0f size %.0f %.0f in %.1f ms", g_panel.w, g_panel.h, g_panel.unit, g_panel.count, g_panel.groups, g_panel.side,
        g_panel.x, g_panel.y, g_panel.wide, g_panel.high, Milliseconds() - begun);
    return 1;
}

/* which of the movements lies there, -1 — none */
static int MoveAt(int x, int y)
{
    int i;
    for (i = 0; i < g_panel.count; i++)
    {
        float dx = x + 0.5f - g_panel.spots[i].x, dy = y + 0.5f - g_panel.spots[i].y;
        if (dx >= 0.5f * g_panel.side && dx < (SLOT_WIDE - 0.5f) * g_panel.side && dy >= 0 && dy < SLOT_HIGH * g_panel.side)
            return i;
    }
    return -1;
}

/* the window takes what the pointer does: nothing lies over the plates, and it is not closing */
static int Takes(BYTE *form)
{
    return !I32AT(form, ASKED) && !I32AT(form, FORGETS) && !(form[STAGE] & 2) && Ready(form);
}

static int HoverOf(BYTE *form)
{
    DWORD under = U32AT(form, HOVER);
    return (under & 0xFFFFFF00u) == OURS && (int)(under & 0xFF) - 1 < g_panel.count ? (int)(under & 0xFF) - 1 : -1;
}

/* ------------------------------------------------------------------ the painting */

/* the window's own ways, which go on from here */
static FormFn g_paint;
static HitFn g_hit;
static ClickFn g_click;
static PadFn g_pad;
static NextFn g_next;
static PlaceFn g_place;
static DWORD g_sound;

enum { NOT_KNOWN, STUDIED, ASIDE, IS_ON };

static int StateOf(int i, int *progress)
{
    int known;
    *progress = 0;
    known = MoveKnown(g_panel.who, g_panel.moves[i].identity, progress);
    if (known == 2)
        *progress = WHOLE;
    else if (known != 1)
        *progress = 0;
    return known == 2 ? MoveOn(g_panel.who, g_panel.moves[i].identity) ? IS_ON : ASIDE : g_study && SameKey(g_study, g_panel.moves[i].identity) ? STUDIED : NOT_KNOWN;
}

static Rgba Of(DWORD rva)
{
    Rgba c;
    memcpy(&c, GAME(rva), 4);
    return c;
}

static void Colour(Rgba c, float clear)
{
    ((ColourFn)GAME(0x1F9AD0))(c.r, c.g, c.b, (BYTE)min(255.0f, c.a * clear + 0.5f));
}

static void Corners(float x0, float y0, float x1, float y1, float u0, float v0, float u1, float v1)
{
    PairFn picture = (PairFn)GAME(0x1F9A20), point = (PairFn)GAME(0x1F98E0);
    picture(u0, v0); point(x0, y1);
    picture(u0, v1); point(x0, y0);
    picture(u1, v1); point(x1, y0);
    picture(u1, v0); point(x1, y1);
}

/* a word by its left upper corner */
static void Write(BYTE *font, const char *s, int n, float x, float top, Rgba c, float clear)
{
    Line l;
    if (n < 1)
        return;
    Put(&l, s, n);
    ((PointerFn)GAME(0x27080))(font);
    Colour(c, clear);
    ((TextFn)GAME(0x27180))(floorf(x + 0.5f), floorf(top + 0.5f) + I32AT(font, 0xC), l.text);
}

/* a text in lines no wider than that, each in the middle; how many there are. «show» 0 — they are only counted */
static int Lines(BYTE *font, const char *s, float middle, float top, float wide, Rgba c, float clear, int show)
{
    int count = 0;
    while (*s)
    {
        int n = 0, fits = 0, w = 0;
        for (n = 0; s[n] && s[n] != '\r' && s[n] != '\n'; n++)
        {
            w += *(const short *)(font + 0x50 + (BYTE)s[n] * 2);
            if (s[n] == ' ')
                fits = n;
            if (w > wide && n > 0 && s[n] != ' ')
                break;
        }
        if (s[n] && s[n] != '\r' && s[n] != '\n' && fits > 0)
            n = fits;
        if (show)
            Write(font, s, n, middle - Wide(font, s, n) / 2.0f, top + count * I32AT(font, 0x1C), c, clear);
        count++;
        s += n;
        if (*s == '\r')
            s++;
        if (*s == '\n')
            s++;
        while (*s == ' ')
            s++;
    }
    return count;
}

/* the narrowest a text can be without another line: no word stands alone in the last one */
static float Even(BYTE *font, const char *s, float wide, float step)
{
    static const Rgba none = {0, 0, 0, 0};
    int count = Lines(font, s, 0, 0, wide, none, 0, 0);
    while (count > 1 && wide > 20 * step && Lines(font, s, 0, 0, wide - step, none, 0, 0) == count)
        wide -= step;
    return wide;
}

/* the glass for words under the panel: as wide as it is; where that is one long row, as wide as the game's own words of a technique (82 units) and under what it tells of */
#define ROUND_WORDS 3.0f

static void Glass(float at, float *x, float *wide)
{
    float unit = (float)g_panel.unit;
    *x = g_panel.x;
    *wide = g_panel.wide;
    if (*wide > 110 * unit)
    {
        *wide = 82 * unit;
        *x = min(max(at - *wide / 2, g_panel.x), g_panel.x + g_panel.wide - *wide);
    }
}

/* what is said of the one under the pointer: its name, what it does, how it stands with it and what a click does */
static void PaintWords(int i, float clear)
{
    BYTE *head = PTRAT(GAME(FONT_HEAD), 0), *text = PTRAT(GAME(FONT_TEXT), 0);
    const SkillMove *m = &g_panel.moves[i], *other = g_study && !SameKey(g_study, m->identity) ? MoveOf(g_study) : NULL;
    Rgba usual = Of(USUAL), done = Of(DONE);
    float unit = (float)g_panel.unit, left, wide, middle, top, y;
    char how[400];
    int progress, state = StateOf(i, &progress), part = progress * 100 / WHOLE, about, says;
    const char *name = m->name ? m->name : "";
    if (state == IS_ON)
        strcpy_s(how, sizeof how, Say(SAY_ON));
    else if (state == ASIDE)
    {
        const SkillMove *one = m->only ? TheOne(g_panel.who, m->start) : NULL;
        _snprintf_s(how, sizeof how, _TRUNCATE, Say(one ? SAY_ASIDE_ONE : SAY_ASIDE), one ? one->name : "");
    }
    else if (state == STUDIED)
        _snprintf_s(how, sizeof how, _TRUNCATE, Say(SAY_STUDY), part);
    else if (progress)
        _snprintf_s(how, sizeof how, _TRUNCATE, Say(other ? SAY_BEGUN_NOW : SAY_BEGUN), part, other ? other->name : "");
    else
        _snprintf_s(how, sizeof how, _TRUNCATE, Say(other ? SAY_NEW_NOW : SAY_NEW), other ? other->name : "");
    Glass(g_panel.spots[i].x + HOLE_X * g_panel.side, &left, &wide);
    middle = left + wide / 2;
    top = g_panel.y + g_panel.high + 3 * unit;
    wide -= 2 * ROUND_WORDS * unit;
    about = m->about ? Lines(text, m->about, 0, 0, wide, usual, 0, 0) : 0;
    says = Lines(text, how, 0, 0, wide, usual, 0, 0);
    ((PlateFn)GAME(0x215150))(left, top, wide + 2 * ROUND_WORDS * unit, 3 * unit + I32AT(head, 0x1C) + (about + says) * I32AT(text, 0x1C) + (about ? 1.5f * unit : 0), 2, 0.72f * clear);
    ((ModeFn)GAME(0x2143B0))(2);
    usual.a = 200;
    y = top + 1.5f * unit;
    Write(head, name, (int)strlen(name), middle - Wide(head, name, (int)strlen(name)) / 2.0f, y, usual, clear);
    y += I32AT(head, 0x1C);
    if (about)
        Lines(text, m->about, middle, y, Even(text, m->about, wide, unit), Of(USUAL), clear * 1.4f, 1);
    y += about * I32AT(text, 0x1C) + (about ? 1.5f * unit : 0);
    done.a = 230;
    Lines(text, how, middle, y, Even(text, how, wide, unit), done, clear, 1);
}

/* The game's own words of a technique, its offers and its question are dark glass: what they lie over goes back meanwhile, and comes again */
#define BACK 0.65f

static float Covered(BYTE *form, int told)
{
    DWORD now = U32AT(GAME(CLOCK), 0), passed = min(now - g_panel.looked, 100);
    float to = I32AT(form, ASKED) || I32AT(form, FORGETS) ? 1.0f : 0, step = g_panel.looked ? passed / 200.0f : 1;
    if (told > 0 && !to)
    {
        /* (41 units to each side of the slot, from 6 under its middle to 20) */
        int x = 0, y = 0, unit = g_panel.unit;
        g_place(form, told, &x, &y);
        if (x - 41 * unit < g_panel.x + g_panel.wide && y + 6 * unit < g_panel.y + g_panel.high && y + 20 * unit > g_panel.y)
            to = 1;
    }
    g_panel.looked = now | 1;
    g_panel.covered = to > g_panel.covered ? min(to, g_panel.covered + step) : max(to, g_panel.covered - step);
    if (g_panel.covered != to)
        ((void (*)(BYTE *, DWORD))GAME(0x2A350))(PTRAT(form, 0x128), 0x23);
    return 1 - BACK * g_panel.covered;
}

/* nothing is under the pointer and nothing is studied, though there is something to study: what to do about it */
static void PaintHint(float clear)
{
    BYTE *text = PTRAT(GAME(FONT_TEXT), 0);
    Rgba done = Of(DONE);
    const char *s = Say(SAY_NOTHING);
    float unit = (float)g_panel.unit, left, wide;
    int i, progress, count, left_ = 0;
    for (i = 0; i < g_panel.count; i++)
    {
        int state = StateOf(i, &progress);
        if (state == STUDIED)
            return;
        left_ |= state == NOT_KNOWN;
    }
    if (!left_)
        return;
    Glass(g_panel.x + g_panel.wide / 2, &left, &wide);
    count = Lines(text, s, 0, 0, wide - 2 * ROUND_WORDS * unit, done, 0, 0);
    ((PlateFn)GAME(0x215150))(left, g_panel.y + g_panel.high + 3 * unit, wide, 3 * unit + count * I32AT(text, 0x1C), 2, 0.72f * clear);
    ((ModeFn)GAME(0x2143B0))(2);
    done.a = 230;
    Lines(text, s, left + wide / 2, g_panel.y + g_panel.high + 4.5f * unit, Even(text, s, wide - 2 * ROUND_WORDS * unit, unit), done, clear, 1);
}

static void PaintPanel(BYTE *form, int told)
{
    BYTE *theme = PTRAT(GAME(THEME), 0), *head = PTRAT(GAME(FONT_HEAD), 0), *text = PTRAT(GAME(FONT_TEXT), 0), *frames = PTRAT(GAME(FRAMES), 0);
    const float *frame = (const float *)GAME(FRAME_AT), *bar = (const float *)GAME(BAR_AT);
    float clear = F32AT(form, CLEAR), away = 1 - F32AT(form, GROWN), dx, dy, side = g_panel.side;
    Rgba usual = Of(USUAL), under = Of(UNDER), done = Of(DONE), gold = done, lines;
    int i, pictures, hover = I32AT(form, ASKED) || I32AT(form, FORGETS) ? -1 : HoverOf(form), state[MOST], progress[MOST], picture = (int)(HOLE * side + 0.5f);
    const char *title = Say(SAY_TITLE);
    if (!theme || !head || !text || !frames || clear < 0.004f)
        return;
    memcpy(&lines, theme + 0x14A, 4);
    clear *= Covered(form, told);
    pictures = Sheet(picture);
    /* it comes out of the middle with the plates */
    dx = floorf((g_panel.w / 2 - g_panel.x - g_panel.wide / 2) * away);
    dy = floorf((g_panel.h / 2 - g_panel.y - g_panel.high / 2) * away);
    ((PlateFn)GAME(0x215150))(g_panel.x + dx, g_panel.y + dy, g_panel.wide, g_panel.high, 2, 0.72f * clear);
    ((ModeFn)GAME(0x2143B0))(2);
    usual.a = gold.a = 200;
    Write(head, title, (int)strlen(title), g_panel.x + dx + (g_panel.wide - Wide(head, title, (int)strlen(title))) / 2, g_panel.title + dy, usual, clear);
    for (i = 0; i < g_panel.groups; i++)
    {
        const char *key = g_panel.moves[g_panel.group[i].first].key;
        if (key)
            Write(text, key, (int)strlen(key), g_panel.group[i].x + dx + (g_panel.group[i].wide - g_panel.group[i].words) / 2, g_panel.group[i].y + dy, Of(USUAL), clear * 1.4f);
    }
    for (i = 0; i < g_panel.count; i++)
        state[i] = StateOf(i, &progress[i]);
    /* the bars, then the lines of the slots over them, as the game does it */
    ((PointerFn)GAME(0x214310))(frames);
    ((PlainFn)GAME(0x1F9840))();
    for (i = 0; i < g_panel.count; i++)
    {
        float x = g_panel.spots[i].x + dx, y = g_panel.spots[i].y + dy + side, part = (float)progress[i] / WHOLE;
        if (progress[i] < 1)
            continue;
        part = part < 0.99f ? part * 0.8f + 0.1f : 1;
        Colour(done, clear * (state[i] == STUDIED || state[i] == IS_ON ? 1 : 0.45f));
        Corners(x, y, x + SLOT_WIDE * side * part, y + 2 * side, bar[0], bar[1], bar[0] + (bar[4] - bar[0]) * part, bar[3]);
    }
    for (i = 0; i < g_panel.count; i++)
    {
        Colour(i == hover ? under : state[i] == STUDIED ? gold : state[i] == IS_ON ? usual : lines, clear);
        Corners(g_panel.spots[i].x + dx, g_panel.spots[i].y + dy, g_panel.spots[i].x + dx + SLOT_WIDE * side, g_panel.spots[i].y + dy + SLOT_HIGH * side, frame[0], frame[1], frame[4], frame[3]);
    }
    ((PlainFn)GAME(0x1F9B50))();
    if (pictures)
    {
        int cell = picture + 2;
        ((PointerFn)GAME(0x214310))(g_sheet);
        ((PlainFn)GAME(0x1F9840))();
        for (i = 0; i < g_panel.count; i++)
        {
            /* (grey — he does not know it, the brighter one he studies; in colour — he does, the dimmer one is put aside) */
            static const BYTE Light[] = {190, 235, 165, 255}, Clear[] = {130, 215, 200, 255};
            int icon = g_panel.moves[i].icon, grey = state[i] == NOT_KNOWN || state[i] == STUDIED;
            float x = floorf(g_panel.spots[i].x + dx + HOLE_X * side - picture / 2.0f + 0.5f), y = floorf(g_panel.spots[i].y + dy + HOLE_Y * side - picture / 2.0f + 0.5f);
            Rgba c;
            if (icon < 0 || icon >= g_icon_count)
                continue;
            c.r = c.g = c.b = i == hover ? 255 : Light[state[i]];
            c.a = Clear[state[i]];
            Colour(c, clear);
            Corners(x, y, x + picture, y + picture, (icon * cell + 1.0f) / (g_icon_count * cell), (grey * cell + 1.0f + picture) / (2 * cell), (icon * cell + 1.0f + picture) / (g_icon_count * cell),
                    (grey * cell + 1.0f) / (2 * cell));
        }
        ((PlainFn)GAME(0x1F9B50))();
    }
    for (i = 0; i < g_panel.count; i++)
    {
        /* (without a picture the first letters of its words stand there) */
        const char *name = g_panel.moves[i].name;
        char first[4];
        int n = 0, k;
        if ((pictures && g_panel.moves[i].icon >= 0 && g_panel.moves[i].icon < g_icon_count) || !name)
            continue;
        for (k = 0; name[k] && n < 3; k++)
            if (name[k] != ' ' && (!k || name[k - 1] == ' '))
                first[n++] = name[k];
        while (n > 1 && Wide(head, first, n) > HOLE * side - 2)
            n--;
        Write(head, first, n, g_panel.spots[i].x + dx + HOLE_X * side - Wide(head, first, n) / 2.0f, g_panel.spots[i].y + dy + HOLE_Y * side - I32AT(head, 0xC) / 2.0f,
              i == hover ? under : state[i] == IS_ON ? usual : lines, clear);
    }
}

/* ------------------------------------------------------------------ the window's ways, led through here */

/* The game's own painting without its words and offers, ours, then those over it: as the game does it, last */
static void OnPaint(BYTE *form)
{
    int told, asked, forgets, ready = 0;
    __try
    {
        ready = Ready(form);
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("skills fault %s", "ready");
    }
    if (!ready)
    {
        g_paint(form);
        return;
    }
    told = I32AT(form, TOLD);
    asked = I32AT(form, ASKED);
    forgets = I32AT(form, FORGETS);
    I32AT(form, TOLD) = I32AT(form, ASKED) = I32AT(form, FORGETS) = 0;
    g_paint(form);
    I32AT(form, TOLD) = told;
    I32AT(form, ASKED) = asked;
    I32AT(form, FORGETS) = forgets;
    if (form[GOING])
        return;
    __try
    {
        int hover = asked || forgets ? -1 : HoverOf(form);
        DWORD now = U32AT(GAME(CLOCK), 0);
        PaintPanel(form, told);
        if (told > 0)
            ((ToldFn)GAME(0x227610))(form, told);
        if (hover >= 0)
        {
            float age;
            if (g_panel.under != (DWORD)hover + 1)
            {
                g_panel.under = hover + 1;
                g_panel.since = now;
            }
            age = (now - g_panel.since) / 200.0f;
            PaintWords(hover, F32AT(form, CLEAR) * min(age, 1));
            if (age < 1)
                ((void (*)(BYTE *, DWORD))GAME(0x2A350))(PTRAT(form, 0x128), 0x23);
        }
        else
        {
            g_panel.under = 0;
            if (!told && !asked && !forgets && F32AT(form, GROWN) >= 0.999f)
                PaintHint(F32AT(form, CLEAR));
        }
        if (asked)
            ((FormFn)GAME(0x227A70))(form);
        else if (forgets)
            ((FormFn)GAME(0x2270B0))(form);
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("skills fault %s", "paint");
    }
}

static DWORD OnHit(BYTE *form, int x, int y, BYTE **who, DWORD *cursor)
{
    DWORD what = g_hit(form, x, y, who, cursor);
    __try
    {
        int i;
        if ((int)what <= 0 && who && *who == form && Takes(form) && (i = MoveAt(x, y)) >= 0)
            return OURS + 1 + i;
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("skills fault %s", "hit");
    }
    return what;
}

/* what a click does with a movement */
static void Choose(int i)
{
    const SkillMove *m = &g_panel.moves[i];
    static const float Here[3] = {0, 0, 0};
    int progress, state = StateOf(i, &progress);
    if (state == STUDIED)
        return;
    if (state == NOT_KNOWN)
    {
        /* what has been studied of another stays where it is */
        EnterCriticalSection(&g_lock);
        MoveLearn(g_panel.who, m->identity, progress);
        g_points = (float)(progress * (double)POINTS / WHOLE);
        g_study = m->identity;
        LeaveCriticalSection(&g_lock);
    }
    else if (state == IS_ON)
        SayOf(m->identity, SAID_ASIDE);
    else
    {
        const SkillMove *one = m->only ? TheOne(g_panel.who, m->start) : NULL;
        if (one && one != m)
            SayOf(one->identity, SAID_ASIDE);
        SayOf(m->identity, SAID_ON);
    }
    Log("skills %s %X", state == NOT_KNOWN ? "study" : state == IS_ON ? "aside" : "on", m->identity);
    if (g_sound)
        /* (as the menus of the game sound, 0x128BC0) */
        ((SoundFn)GAME(0xCD130))(PTRAT(GAME(SOUNDS), 0), g_sound, Here, 0.06f, 1, 0x4060);
    ((void (*)(BYTE *, DWORD))GAME(0x2A350))(PTRAT(g_panel.form, 0x128), 0x23);
}

static DWORD OnClick(BYTE *form, BYTE *mouse, WORD how)
{
    __try
    {
        /* (2 — the right button, which closes the window; 0x2000 — the button goes up again where it went down) */
        if (!(how & 2) && HoverOf(form) >= 0 && Takes(form))
        {
            if (how & 0x2000)
                Choose(HoverOf(form));
            return 0x10;
        }
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("skills fault %s", "click");
    }
    return g_click(form, mouse, how);
}

/* ------------------------------------------------------------------ a gamepad: a button chooses, a stick goes from one to the next */

static __int64 OnPad(BYTE *form, DWORD what, float how)
{
    __try
    {
        if (what == 0x100 && HoverOf(form) >= 0 && Takes(form))
        {
            Choose(HoverOf(form));
            return 0;
        }
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("skills fault %s", "pad");
    }
    return g_pad(form, what, how);
}

static void OnPlace(BYTE *form, DWORD what, int *x, int *y)
{
    if ((what & 0xFFFFFF00u) == OURS && g_panel.form == form && (int)(what & 0xFF) <= g_panel.count && (what & 0xFF))
    {
        const Spot *s = &g_panel.spots[(what & 0xFF) - 1];
        *x = (int)(s->x + HOLE_X * g_panel.side);
        *y = (int)(s->y + HOLE_Y * g_panel.side);
        return;
    }
    g_place(form, what, x, y);
}

/* the farther and the more aside, the worse (as 0x224630 counts it); below 0 — it does not lie that way */
static float Worth(float dx, float dy, const float *way)
{
    float far_ = sqrtf(dx * dx + dy * dy), along;
    if (far_ < 1)
        return -1;
    along = (dx * way[0] + dy * way[1]) / far_;
    return along < 0.3f ? -1 : far_ / (along * along);
}

/* From a slot of the game's the game looks for the next one itself, and one of ours may lie nearer; from one of ours all are looked at alike */
static DWORD OnNext(BYTE *form, int *x, int *y, const float *way)
{
    int fx = *x, fy = *y, i, hover, px, py, bx = 0, by = 0;
    DWORD what, from = U32AT(form, HOVER);
    __try
    {
        float worth, least = -1;
        if (!Takes(form))
            return g_next(form, x, y, way);
        hover = HoverOf(form);
        if (hover < 0)
        {
            what = g_next(form, x, y, way);
            if (what && (what >> 8) == (from >> 8))
                return what;
            bx = *x, by = *y;
            least = what ? Worth((float)(bx - fx), (float)(by - fy), way) : -1;
        }
        else
            for (what = 0, i = 0; i < 30; i++)
            {
                DWORD slot = (DWORD)(i / 5 + 1) << 8 | (i % 5 + 1);
                if (((CanFn)GAME(0x223E30))(form, slot) < 1)
                    continue;
                g_place(form, slot, &px, &py);
                worth = Worth((float)(px - fx), (float)(py - fy), way);
                if (worth >= 0 && (least < 0 || worth < least))
                    least = worth, what = slot, bx = px, by = py;
            }
        for (i = 0; i < g_panel.count; i++)
        {
            if (i == hover)
                continue;
            OnPlace(form, OURS + 1 + i, &px, &py);
            worth = Worth((float)(px - fx), (float)(py - fy), way);
            if (worth >= 0 && (least < 0 || worth < least))
                least = worth, what = OURS + 1 + i, bx = px, by = py;
        }
        if (what)
            *x = bx, *y = by;
        return what;
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("skills fault %s", "next");
    }
    return 0;
}

/* ------------------------------------------------------------------ the save */

#define KEPT_MAGIC 0x314B4D45u      /* EMK1 */

static int KeptWrite(DWORD *to)
{
    int i, n = g_kept_count;
    if (!g_study && !n)
        return 0;
    to[0] = g_study;
    memcpy(&to[1], &g_points, 4);
    to[2] = n;
    for (i = 0; i < n; i++)
    {
        to[3 + i * 2] = g_kept[i].identity;
        to[4 + i * 2] = g_kept[i].said;
    }
    return 3 + n * 2;
}

static void KeptAnew(void)
{
    EnterCriticalSection(&g_lock);
    g_study = 0;
    g_points = 0;
    InterlockedExchange(&g_kept_count, 0);
    LeaveCriticalSection(&g_lock);
}

static void KeptRead(const DWORD *from, int words)
{
    int i;
    KeptAnew();
    EnterCriticalSection(&g_lock);
    if (words >= 3)
    {
        g_study = from[0];
        memcpy(&g_points, &from[1], 4);
        if (!(g_points >= 0 && g_points < POINTS))
            g_points = 0;
        for (i = 0; i < (int)from[2] && i < MOST_KEPT && 5 + i * 2 <= words; i++)
            SayOf(from[3 + i * 2], from[4 + i * 2] <= SAID_ASIDE ? (LONG)from[4 + i * 2] : NOT_SAID);
    }
    LeaveCriticalSection(&g_lock);
    Log("skills read studied=%X points=%.0f said=%ld", g_study, g_points, g_kept_count);
}

static const KeptPart Kept = {"_eck_moves", KEPT_MAGIC, 3 + MOST_KEPT * 2, KeptWrite, KeptRead, KeptAnew};

/* ------------------------------------------------------------------ the way in */

static const struct { int slot; DWORD was; void *ours, *game; } Ways[] = {
    {0x1A0, 0x226520, (void *)OnPaint, &g_paint}, {0x120, 0x225130, (void *)OnHit, &g_hit},   {0x138, 0x2241A0, (void *)OnClick, &g_click},
    {0x150, 0x224B90, (void *)OnPad, &g_pad},     {0x158, 0x224630, (void *)OnNext, &g_next}, {0x130, 0x224570, (void *)OnPlace, &g_place},
};

/* in the main thread, which is the one that draws */
static char Begin(void *data)
{
    const SkillMove *moves = NULL;
    int i, kept = KeepWith(&Kept);
    DWORD old;
    (void)data;
    for (i = 0; i < (int)(sizeof Ways / sizeof Ways[0]); i++)
    {
        void **at = (void **)(GAME(CLASS) + Ways[i].slot);
        if (!VirtualProtect(at, 8, PAGE_READWRITE, &old))
            continue;
        *(void **)Ways[i].game = *at;
        *at = Ways[i].ours;
        VirtualProtect(at, 8, old, &old);
    }
    g_sound = ((SoundOfFn)GAME(0xCC810))(GameString("MenuClick", 9));
    InterlockedExchange(&g_ready, 1);
    Log("skills on moves=%d icons=%d kept=%d sound=%lu", SkillMoves(&moves), g_icon_count, kept, g_sound);
    return 0;
}

void SkillsStart(BYTE *image, const wchar_t *dir)
{
    const SkillMove *moves = NULL;
    int i, count = SkillMoves(&moves);
    if (count < 1)
        return;
    if (!PlacesRight(image, Places, sizeof Places / sizeof Places[0], "skills"))
        return;
    for (i = 0; i < (int)(sizeof Ways / sizeof Ways[0]); i++)
        if (*(BYTE **)(GAME(CLASS) + Ways[i].slot) != GAME(Ways[i].was))
        {
            Log("skills off way=%X", Ways[i].slot);
            return;
        }
    if (!QueuesReady())
        return;
    for (i = 0; i < SAYS; i++)
        WideCharToMultiByte(1251, 0, Words[i].russian, -1, g_say[i], sizeof g_say[i], NULL, NULL);
    InitializeCriticalSection(&g_lock);
    LoadIcons(dir);
    *(void **)&g_learn = Detour(0x17BD30, 8, (void *)OnLearn);
    *(void **)&g_page = Detour(0x1DD9B0, 11, (void *)OnPage);
    *(void **)&g_store = Detour(0x1D88A0, 10, (void *)OnStore);
    if (!g_learn || !g_page || !g_store)
    {
        Log("skills off page=none");
        return;
    }
    ((QueueFn)GAME(0x1A890))(GAME(MAIN_QUEUE), Begin, NULL);
}
