/*
 * The game in Russian and in English, chosen in the game's own settings (0.9.59; the user's points 32 and 33), and its menus without «Manual».
 *
 * - eck_words.bin beside the exe (Eck.Core GameWords.Write) has the kit's translation: the constants of the exe by their places, the names in its tables,
 *   the texts of its data by length and CRC-32. The kit has no English text of the game, the module takes the English words from the game itself.
 * - First everything is compared: the letters of every constant, every place that points at it, every call that is to be ours. One difference (another
 *   build, a game with a translation of somebody else's) — nothing is touched, the log says why.
 * - The constants are strings nobody owns (their count of owners is -1), so to speak the other language is to point at the other string: the operands in
 *   the code, the pointers in the tables, and whatever the game has already put into its windows (one walk over its memory). No string is written over.
 * - The texts of the data (things, books, powers, talks) are read by the game a new every time they are shown: there the Russian one is given instead.
 *   Saves keep what the data have, not what is shown.
 * - A thing's description is a sentence made of pieces («A » + «well made» + «battle axe» + «in good condition»): Russian ones are made here, with the
 *   endings the noun asks for.
 * - The menu's title font has Latin capitals only: the Russian ones come from a picture of the kit's own.
 */
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <psapi.h>
#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include "eck_game.h"

/* ------------------------------------------------------------------ the file */

typedef struct { DWORD rva, length, crc, first, count, text; } Constant;
typedef struct { DWORD rva, pointer; } Place;
typedef struct { DWORD rva, length, crc; char russian[16]; } Name;
typedef struct { DWORD crc, length, gender, text; } Text;
typedef struct { WORD code, cell; int advance; } Letter;

typedef struct
{
    char magic[8];
    DWORD language, titles, constants, places, names, texts, phrases, letters;
} Head;

enum { P_WEIGHT = 0, P_QUALITY = 8, P_WEAR_A = 23, P_WEAR_B = 34, P_KIND = 44, P_WEAR_TOOL = 52, P_MADE = 58, P_IT, P_AND, P_BUT, P_LANGUAGE, P_RUSSIAN, P_ENGLISH, PHRASES };
enum { RUSSIAN = 1, ENGLISH = 2 };

static BYTE *g_file;
static DWORD g_file_length;
static const Head *g_head;
static const Constant *g_constants;
static const Place *g_places;
static const Name *g_names;
static const Text *g_texts;
static const DWORD *g_phrase;
static const Letter *g_letters;
static int g_cell_w, g_cell_h, g_left, g_foot, g_columns, g_rows, g_side;
static const char *g_picture;
static const BYTE *g_strings;
static DWORD g_strings_length;

/* where our strings lie in g_near (their letters; the head lies before them). Never as pointers: the walk over the memory would take them for the game's */
static DWORD *g_const_at, *g_text_at;
static char (*g_name_en)[16];
static BYTE *g_near, *g_near_end;                    /* our strings, where 32 bits reach */
static BYTE *g_table;                                /* the settings' controls with three more */
static WORD *g_en_index, *g_ru_index;                /* which constant begins at this place */
static DWORD g_en_low, g_en_span;
static DWORD g_say_language, g_say_russian, g_say_english;
static short g_letter_of[256];
#define NOBODY 0xFFFF
static WORD *g_owner;                                /* whose string a place points at: the kit itself turns some in a copy («EXIT» after death is «RESTART») */
static wchar_t g_choice[MAX_PATH];
static volatile LONG g_words_on, g_language = ENGLISH;

#define RU(i) ((char *)g_near + g_const_at[i])
#define EN(i) ((char *)GAME(g_constants[i].rva))

/* (a copy without the game's words in Russian is the English game: what the kit itself says there is English as well. Till 0.9.80 it was Russian, and players abroad read a line they could not) */
int WordsEnglish(void) { return !WordsRussian(); }
int WordsRussian(void) { return g_words_on && g_language == RUSSIAN; }

static DWORD g_crc_table[256];

static DWORD Crc(const void *p, int n)
{
    const BYTE *b = (const BYTE *)p;
    DWORD c = 0xFFFFFFFF;
    int i, k;
    if (!g_crc_table[1])
        for (i = 0; i < 256; i++)
        {
            DWORD v = (DWORD)i;
            for (k = 0; k < 8; k++)
                v = v & 1 ? v >> 1 ^ 0xEDB88320 : v >> 1;
            g_crc_table[i] = v;
        }
    for (i = 0; i < n; i++)
        c = c >> 8 ^ g_crc_table[(BYTE)(c ^ b[i])];
    return ~c;
}

static const char *Phrase(int i, int *n)
{
    const BYTE *s = g_strings + g_phrase[i];
    *n = *(const int *)s;
    return (const char *)s + 4;
}

static int Load(const wchar_t *dir)
{
    wchar_t path[MAX_PATH];
    HANDLE f;
    LARGE_INTEGER size;
    DWORD got = 0, i;
    const BYTE *p, *end;
    _snwprintf_s(path, MAX_PATH, _TRUNCATE, L"%s\\eck_words.bin", dir);
    f = CreateFileW(path, GENERIC_READ, FILE_SHARE_READ, NULL, OPEN_EXISTING, 0, NULL);
    if (f == INVALID_HANDLE_VALUE)
        return 0;
    if (GetFileSizeEx(f, &size) && size.QuadPart > (LONGLONG)sizeof(Head) && size.QuadPart < 16 * 1024 * 1024 && (g_file = (BYTE *)HeapAlloc(GetProcessHeap(), 0, (SIZE_T)size.QuadPart)) != NULL)
        ReadFile(f, g_file, (DWORD)size.QuadPart, &got, NULL);
    CloseHandle(f);
    if (!g_file || got != (DWORD)size.QuadPart || memcmp(g_file, "ECKWORD1", 8))
    {
        Log("words off file=not-ours");
        return 0;
    }
    g_file_length = got;
    g_head = (const Head *)g_file;
    p = g_file + sizeof(Head);
    end = g_file + got;
    if (g_head->constants > 20000 || g_head->places > 60000 || g_head->names > 5000 || g_head->texts > 60000 || g_head->phrases != PHRASES || g_head->letters > 200)
        goto bad;
    g_constants = (const Constant *)p; p += g_head->constants * sizeof(Constant);
    g_places = (const Place *)p; p += g_head->places * sizeof(Place);
    g_names = (const Name *)p; p += g_head->names * sizeof(Name);
    g_texts = (const Text *)p; p += g_head->texts * sizeof(Text);
    g_phrase = (const DWORD *)p; p += g_head->phrases * 4;
    if (g_head->letters)
    {
        const int *n = (const int *)p;
        if (p + 28 + 16 + g_head->letters * sizeof(Letter) > end)
            goto bad;
        g_cell_w = n[0]; g_cell_h = n[1]; g_left = n[2]; g_foot = n[3]; g_columns = n[4]; g_rows = n[5]; g_side = n[6];
        g_picture = (const char *)p + 28;
        g_letters = (const Letter *)(p + 28 + 16);
        p += 28 + 16 + g_head->letters * sizeof(Letter);
        if (g_cell_w < 8 || g_cell_h < 8 || g_columns < 1 || g_side < 64 || g_columns * g_cell_w > g_side || g_rows * g_cell_h > g_side)
            goto bad;
    }
    if (p + 4 > end)
        goto bad;
    g_strings_length = *(const DWORD *)p;
    g_strings = p + 4;
    if (g_strings + g_strings_length != end)
        goto bad;
#define STRING_OK(at) ((at) + 5 <= g_strings_length && *(const DWORD *)(g_strings + (at)) <= 60000 && (at) + 5 + *(const DWORD *)(g_strings + (at)) <= g_strings_length)
    for (i = 0; i < g_head->constants; i++)
        if (!STRING_OK(g_constants[i].text) || g_constants[i].first + g_constants[i].count > g_head->places)
            goto bad;
    for (i = 0; i < g_head->texts; i++)
        if (!STRING_OK(g_texts[i].text))
            goto bad;
    for (i = 0; i < g_head->phrases; i++)
        if (!STRING_OK(g_phrase[i]))
            goto bad;
    return 1;
bad:
    Log("words off file=broken");
    return 0;
}

/* ------------------------------------------------------------------ the game's side */

typedef void (*AssignFn)(char **to, const char *s);
typedef void (*SetLengthFn)(char **s, __int64 n, int page);
typedef char *(*UniqueFn)(char **s);
typedef char (*ThingFn)(void *library, int id, char **text);
typedef void (*PowerFn)(void *table, char **text, DWORD index);
typedef void (*SayFn)(void *talk, char **text);
typedef void (*DescribeFn)(BYTE *item, char **title, char **text);
typedef char (*TitleFn)(char **text, DWORD id);
typedef int (*WideFn)(const char *s);
typedef float (*DrawFn)(float x, float y, const char *s);
typedef void (*FormFn)(BYTE *form);
typedef BYTE *(*ControlFn)(BYTE *form, WORD id);
typedef void (*PairFn)(float a, float b);
typedef void (*PlainFn)(void);
typedef void (*BindFn)(void *texture);
typedef char (*FontFn)(BYTE *font, DWORD flags);
typedef void (*MenuFn)(void *menu);
typedef void (*MenuOfFn)(int kind);

#define ASSIGN 0x80F0
#define SET_LENGTH 0x8F40
#define UNIQUE 0x90F0
#define TITLE_FONT 0x49A680   /* i32 +8 width and +0xC height of a cell, +0x18 a space, +0x20 what lies left of the ink, +0x28 the overlap, +0x30 the picture, i16[256] +0x50 */
#define TITLE_RECORD 0x2AD130 /* the same before the window's size changed it */
#define MENU_A 0x4F0170
#define MENU_B 0x4F01B0

enum { ON_THING, ON_POWER, ON_SAY, ON_CLOTHES, ON_TOOL, ON_NAME, ON_WIDE, ON_DRAW, ON_STATES, OURS };

static const DWORD Was[OURS] = {0x6ECB0, 0x26F790, 0x1BDA10, 0x1F0430, 0x1F0F30, 0x1014F0, 0x276A0, 0x27700, 0xA83D0};

static const struct { DWORD rva; int ours; } Calls[] = {
    {0x101499, ON_THING}, {0x1014BB, ON_THING}, {0x1014CF, ON_THING},                              /* a thing's title and description, books, letters */
    {0x1D9BE2, ON_POWER}, {0x1D9D72, ON_POWER}, {0x1D9F65, ON_POWER}, {0x1DA1E7, ON_POWER},        /* the tree of powers */
    {0x1C1994, ON_SAY}, {0x1C1B76, ON_SAY},                                                        /* the lines of a talk before their {…} are filled in */
    {0x10DAF3, ON_CLOTHES}, {0x10E139, ON_CLOTHES}, {0x2967C6, ON_CLOTHES},
    {0x10DCAB, ON_TOOL}, {0x10E15D, ON_TOOL}, {0x296F7A, ON_TOOL},
    {0x24D9BF, ON_NAME}, {0x1CFD50, ON_NAME},                                                      /* a title inside of a companion's phrase */
    {0x1284B1, ON_WIDE}, {0x12A4D4, ON_WIDE},
    {0x129242, ON_DRAW}, {0x12928E, ON_DRAW}, {0x1292AA, ON_DRAW}, {0x1293D1, ON_DRAW}, {0x129409, ON_DRAW}, {0x12941B, ON_DRAW}, {0x12A51A, ON_DRAW},
    {0xA9690, ON_STATES}, {0xA8B2B, ON_STATES},                                                    /* the settings' window sets its boxes */
};
#define CALLS ((int)(sizeof Calls / sizeof Calls[0]))

/* changes of the code and of the tables: what is there, what goes there */
typedef struct { const char *name; DWORD rva; int length; BYTE was[10], ours[10]; } Change;

/* the settings: 28 pixels more for one more row (the table of the controls and their number are put in by Settings()) */
static const Change Room[] = {
    {"SettingsHigh", 0xA951B, 4, {0x18, 2, 0, 0}, {0x34, 2, 0, 0}},
    {"PanelHigh", 0xA95B5, 4, {0x98, 1, 0, 0}, {0xB4, 1, 0, 0}},
    {"ButtonsLow", 0x2B2AF0 + 5 * 0x68 + 6, 2, {0x74, 0}, {0x7B, 0}},
};
#define ROOM ((int)(sizeof Room / sizeof Room[0]))

/* «Manual» out of the menu of the game and of the first menu: one item less, those after it one place up, in the list and in what a click does */
static const Change Manual[] = {
    {"EscCount", 0x122F78, 4, {4, 0, 0, 0}, {3, 0, 0, 0}},
    {"EscClick", 0x1285AA + 3, 7, {0x74, 0x51, 0x83, 0xE8, 1, 0x74, 0x64}, {0x74, 0x69, 0x0F, 0x1F, 0, 0x66, 0x90}},
    {"MainCount", 0x122D24, 4, {6, 0, 0, 0}, {5, 0, 0, 0}},
    {"MainClick", 0x1288F0 + 3, 7, {0x74, 0x4B, 0x83, 0xE8, 1, 0x74, 0x5A}, {0x74, 0x5F, 0x0F, 0x1F, 0, 0x66, 0x90}},
};

/* the operands of the items after «Manual»: what they point at now («SETTINGS» and «EXIT»); a change of the language keeps them so */
static const struct { DWORD place, constant; } Moved[] = {{0x122FCE, 0x313D18}, {0x122FE8, 0x313D40}, {0x122D87, 0x313D18}, {0x122DA1, 0x313D40}};
#define MANUAL ((int)(sizeof Manual / sizeof Manual[0]))
#define MOVED ((int)(sizeof Moved / sizeof Moved[0]))
static int g_no_manual;

/* the code around: what the functions we call and the tables we read are */
static const Site Places[] = {
    {"Assign", ASSIGN, 12, "53 56 48 8D 64 24 D8 48 89 CB 48 89"},
    {"SetLength", SET_LENGTH, 12, "53 57 56 41 54 48 8D 64 24 D8 48 89"},
    {"Unique", UNIQUE, 12, "53 48 8D 64 24 E0 48 8B 19 48 83 39"},
    {"SettingsTable", 0xA95CE, 7, "48 8D 15 CB 98 20 00"},
    {"SettingsCount", 0xA95DB, 6, "41 B8 1A 00 00 00"},
};

static int Same(const BYTE *at, const BYTE *what, int n)
{
    __try
    {
        return memcmp(at, what, n) == 0;
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        return 0;
    }
}

static int ChangesRight(const Change *c, int count)
{
    int i, ok = 1;
    for (i = 0; i < count; i++)
        if (!Same(GAME(c[i].rva), c[i].was, c[i].length))
        {
            Log("words place=%s rva=%lX differs", c[i].name, c[i].rva);
            ok = 0;
        }
    return ok;
}

/* one write into the code or the constant tables of the game */
static int Put(DWORD rva, const void *what, int n)
{
    BYTE *at = GAME(rva);
    DWORD old;
    if (!VirtualProtect(at, n, PAGE_EXECUTE_READWRITE, &old))
        return 0;
    memcpy(at, what, n);
    VirtualProtect(at, n, old, &old);
    FlushInstructionCache(GetCurrentProcess(), at, n);
    return 1;
}

static __int64 LengthOf(const char *s) { return s ? *(const __int64 *)(s - 8) : 0; }

/* the constant that begins here, -1 — none of ours */
static int ConstantAt(const BYTE *at)
{
    DWORD i;
    for (i = 0; i < g_head->constants; i++)
        if (at == GAME(g_constants[i].rva))
            return (int)i;
    return -1;
}

/* every constant, name, place and call as in V 0.9.5.2g: how many are not */
static int Different(void)
{
    DWORD i, k;
    int wrong = 0, lost = 0;
    __try
    {
        for (i = 0; i < g_head->constants; i++)
        {
            const Constant *c = &g_constants[i];
            const char *s = (const char *)GAME(c->rva);
            if (*(const __int64 *)(s - 16) != -1 || LengthOf(s) != c->length || Crc(s, (int)c->length) != c->crc)
            {
                wrong++;
                continue;
            }
            for (k = c->first; k < c->first + c->count; k++)
            {
                const BYTE *at = GAME(g_places[k].rva), *to = g_places[k].pointer ? *(BYTE *const *)at : at + 4 + *(const int *)at;
                int owner = to == (const BYTE *)s ? (int)i : ConstantAt(to);
                /* an instruction the kit has changed in this copy is left to it; many of them — not the game we know */
                g_owner[k] = (WORD)(owner < 0 ? NOBODY : owner);
                if (owner < 0)
                {
                    Log("words place=%lX points elsewhere", g_places[k].rva);
                    if (++lost > 16)
                        wrong++;
                }
            }
        }
        for (i = 0; i < g_head->names; i++)
        {
            const char *s = (const char *)GAME(g_names[i].rva);
            if (g_names[i].length > 15 || s[g_names[i].length] || Crc(s, (int)g_names[i].length) != g_names[i].crc)
                wrong++;
        }
        for (i = 0; i < (DWORD)CALLS; i++)
        {
            const BYTE *at = GAME(Calls[i].rva);
            if (at[0] != 0xE8 || at + 5 + *(const int *)(at + 1) != GAME(Was[Calls[i].ours]))
            {
                Log("words call=%lX differs", Calls[i].rva);
                wrong++;
            }
        }
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        return -1;
    }
    return wrong;
}

/* ------------------------------------------------------------------ our strings: as the game's constants are */

static DWORD MakeString(BYTE **at, const char *s, int n, DWORD gender, const char *like)
{
    BYTE *b = *at;
    /* the page and the size of a letter as the game's own has them: strings of different pages are converted when put together */
    *(DWORD *)b = like ? *(const DWORD *)(like - 24) : 0x10000;
    *(DWORD *)(b + 4) = 0xECC0 + gender;
    *(__int64 *)(b + 8) = -1;
    *(__int64 *)(b + 16) = n;
    memcpy(b + 24, s, n);
    b[24 + n] = 0;
    *at = b + ((24 + n + 1 + 15) & ~15);
    return (DWORD)(b + 24 - g_near);
}

static SIZE_T RoomFor(DWORD text) { return (24 + *(const DWORD *)(g_strings + text) + 1 + 15) & ~15u; }

static int MakeStrings(void)
{
    SIZE_T size = 0x68 * 32 + 4096;
    DWORD i, high = 0;
    BYTE *at;
    int n;
    const char *s;
    for (i = 0; i < g_head->constants; i++)
        size += RoomFor(g_constants[i].text);
    for (i = 0; i < g_head->texts; i++)
        size += RoomFor(g_texts[i].text);
    size = (size + 0xFFF) & ~(SIZE_T)0xFFF;
    if ((g_near = NearBlock(size)) == NULL)
        return 0;
    g_near_end = g_near + size;
    g_const_at = (DWORD *)HeapAlloc(GetProcessHeap(), HEAP_ZERO_MEMORY, (g_head->constants + 1) * 4);
    g_text_at = (DWORD *)HeapAlloc(GetProcessHeap(), HEAP_ZERO_MEMORY, (g_head->texts + 1) * 4);
    g_name_en = (char(*)[16])HeapAlloc(GetProcessHeap(), HEAP_ZERO_MEMORY, (g_head->names + 1) * 16);
    g_ru_index = (WORD *)HeapAlloc(GetProcessHeap(), HEAP_ZERO_MEMORY, (size / 16 + 1) * 2);
    if (!g_const_at || !g_text_at || !g_name_en || !g_ru_index)
        return 0;
    at = g_near;
    g_en_low = 0xFFFFFFFF;
    for (i = 0; i < g_head->constants; i++)
    {
        const BYTE *t = g_strings + g_constants[i].text;
        g_const_at[i] = MakeString(&at, (const char *)t + 4, *(const int *)t, 0, EN(i));
        g_ru_index[(g_const_at[i] - 24) / 16] = (WORD)(i + 1);
        if (g_constants[i].rva < g_en_low)
            g_en_low = g_constants[i].rva;
        if (g_constants[i].rva > high)
            high = g_constants[i].rva;
    }
    g_en_low &= ~7u;
    g_en_span = high - g_en_low + 8;
    g_en_index = (WORD *)HeapAlloc(GetProcessHeap(), HEAP_ZERO_MEMORY, (g_en_span / 8 + 1) * 2);
    if (!g_en_index)
        return 0;
    for (i = 0; i < g_head->constants; i++)
    {
        if (g_constants[i].rva & 7)
            return 0; /* the game's constants lie by eight */
        g_en_index[(g_constants[i].rva - g_en_low) / 8] = (WORD)(i + 1);
    }
    for (i = 0; i < g_head->texts; i++)
    {
        const BYTE *t = g_strings + g_texts[i].text;
        g_text_at[i] = MakeString(&at, (const char *)t + 4, *(const int *)t, g_texts[i].gender, NULL);
    }
    s = Phrase(P_LANGUAGE, &n); g_say_language = MakeString(&at, s, n, 0, NULL);
    s = Phrase(P_RUSSIAN, &n); g_say_russian = MakeString(&at, s, n, 0, NULL);
    s = Phrase(P_ENGLISH, &n); g_say_english = MakeString(&at, s, n, 0, NULL);
    g_table = at;
    memset(g_letter_of, -1, sizeof g_letter_of);
    for (i = 0; i < g_head->letters; i++)
        if (g_letters[i].code < 256)
            g_letter_of[g_letters[i].code] = (short)i;
    return 1;
}

/* the Russian for a text of the game's data; NULL — the kit has none (a text of the author's own) */
static char *RussianFor(const char *s)
{
    int n = (int)LengthOf(s), low = 0, high = (int)g_head->texts - 1;
    DWORD crc;
    if (n < 1 || (BYTE *)s >= g_near && (BYTE *)s < g_near_end)
        return NULL;
    crc = Crc(s, n);
    while (low <= high)
    {
        int mid = (low + high) / 2;
        const Text *t = &g_texts[mid];
        if (t->crc == crc && t->length == (DWORD)n)
            return (char *)g_near + g_text_at[mid];
        if (t->crc < crc || t->crc == crc && t->length < (DWORD)n)
            low = mid + 1;
        else
            high = mid - 1;
    }
    return NULL;
}

static void Translate(char **text)
{
    char *ru = text && *text ? RussianFor(*text) : NULL;
    if (ru)
        ((AssignFn)GAME(ASSIGN))(text, ru);
}

/* a string the game owns */
static void SetText(char **to, const char *s, int n)
{
    char *at;
    ((AssignFn)GAME(ASSIGN))(to, NULL);
    if (n < 1)
        return;
    ((SetLengthFn)GAME(SET_LENGTH))(to, n, 0);
    at = ((UniqueFn)GAME(UNIQUE))(to);
    memcpy(at, s, n);
}

/* ------------------------------------------------------------------ Russian letters (Windows-1251) */

static int IsRussian(BYTE c) { return c >= 0xC0 || c == 0xA8 || c == 0xB8; }
static BYTE Small(BYTE c) { return c >= 0xC0 && c < 0xE0 ? c + 0x20 : c == 0xA8 ? 0xB8 : c; }
static BYTE Capital(BYTE c) { return c >= 0xE0 ? c - 0x20 : c == 0xB8 ? 0xA8 : c >= 'a' && c <= 'z' ? c - 32 : c; }

/* 0 m, 1 f, 2 n, 3 many: the kit's strings say it themselves, for an author's own the first word is asked */
static int GenderOf(const char *s)
{
    int n = (int)LengthOf(s), i = 0;
    BYTE a, b;
    if ((BYTE *)s >= g_near && (BYTE *)s < g_near_end)
    {
        DWORD g = *(const DWORD *)(s - 20) - 0xECC0;
        if (g >= 1 && g <= 4)
            return (int)g - 1;
    }
    while (i < n && !IsRussian((BYTE)s[i]))
        i++;
    while (i < n && IsRussian((BYTE)s[i]))
        i++;
    if (i < 2)
        return 0;
    b = Small((BYTE)s[i - 1]);
    a = Small((BYTE)s[i - 2]);
    if (b == 0xFF && (a == 0xE0 || a == 0xFF) || b == 0xE0 || b == 0xFF) /* -ая, -яя, -а, -я */
        return 1;
    if (b == 0xE5 && (a == 0xFB || a == 0xE8) || b == 0xFB || b == 0xE8) /* -ые, -ие, -ы, -и */
        return 3;
    if (b == 0xE5 || b == 0xEE)                                          /* -ое, -ее, -о, -е */
        return 2;
    return 0;
}

/* the form of «лёгкий|лёгкая|лёгкое|лёгкие» */
static int Form(int phrase, int form, char *to)
{
    int n, i, at = 0, k = 0;
    const char *s = Phrase(phrase, &n);
    for (i = 0; i <= n && k <= form; i++)
        if (i == n || s[i] == '|')
        {
            if (k == form)
            {
                memcpy(to, s + at, i - at);
                return i - at;
            }
            at = i + 1;
            k++;
        }
    return 0;
}

typedef struct { char s[4096]; int n; } Line;

static void Add(Line *l, const char *s, int n)
{
    if (n > 0 && l->n + n < (int)sizeof l->s)
    {
        memcpy(l->s + l->n, s, n);
        l->n += n;
    }
}

static void AddForm(Line *l, int phrase, int form)
{
    char t[128];
    Add(l, t, Form(phrase, form, t));
}

/* one of the game's steps the per cent falls into (its own table: 24 bytes, the least and the most at +16 and +17); of several one by <pick> */
static int StepOf(DWORD table, int count, int percent, DWORD pick)
{
    int i, found[16], n = 0;
    for (i = 0; i < count && n < 16; i++)
    {
        const BYTE *e = GAME(table) + i * 24;
        if (e[16] <= percent && percent <= e[17])
            found[n++] = i;
    }
    return n ? found[pick % n] : count / 2;
}

/* «хорошей работы, в хорошем состоянии»: the same word twice */
static int SameWord(const char *quality, int nq, const char *wear, int nw)
{
    return nq > 5 && nw > 7 && !memcmp(quality, wear + 2, 5);
}

/* what 0x1F0430 (clothes and armour) and 0x1F0F30 (weapons and tools) do in English */
static void Describe(int tool, BYTE *item, char **title, char **text)
{
    static Line in, l;
    char quality[128], word[64];
    int none = tool ? *(int *)(item + 4) == -1 : *(int *)(item + 0x1AC) == -1;
    int n = (int)LengthOf(*text), mark = 0, weight = 0, i, gender, nq = 0, wear, good, plain = 0, rest = 0, q = 0, w = 0;
    DWORD pick;
    if (n <= 2 || n > 3500)
        return;
    gender = GenderOf(*text);
    in.n = l.n = 0;
    Add(&in, *text, n);
    pick = Crc(*text, n) ^ (DWORD)((ULONG_PTR)item >> 4);
    if (in.s[0] == '-')
    {
        memmove(in.s, in.s + 1, --in.n);
        plain = 1;
    }
    if (in.n > 4 && in.s[in.n - 1] == ']' && in.s[in.n - 4] == '[')
    {
        mark = in.s[in.n - 2]; /* q — how it is made and its condition, c — the condition */
        in.n -= 4;
    }
    while (in.n > 0 && in.s[in.n - 1] == ' ')
        in.n--;
    if (!none)
    {
        q = (int)floor((tool ? item[0xC] : item[0x1B0]) / 2.55 + 0.5);
        w = (int)floor((tool ? item[0xD] : item[0x1B1]) / 2.55 + 0.5);
        weight = tool ? 0 : item[0x1AA];
        if (weight > 8)
            weight = 0;
        if (!mark)
        {
            /* a sentence after the name stays as it is */
            for (i = 0; i < in.n && in.s[i] != '.'; i++)
                ;
            rest = i + 1;
            n = in.n;
            in.n = i;
            if (rest > n)
                rest = n;
        }
    }
    /* the place of the word about its weight */
    for (i = 0; i < in.n && in.s[i] != 0x10; i++)
        ;
    if (i < in.n)
    {
        Add(&l, in.s, i);
        if (weight)
            AddForm(&l, P_WEIGHT + weight - 1, gender);
        i += weight || i + 1 >= in.n || in.s[i + 1] != ' ' ? 1 : 2;
        Add(&l, in.s + i, in.n - i);
    }
    else
    {
        if (weight && !mark)
        {
            AddForm(&l, P_WEIGHT + weight - 1, gender);
            Add(&l, " ", 1);
            in.s[0] = (char)Small((BYTE)in.s[0]);
        }
        Add(&l, in.s, in.n);
    }
    if (!none)
    {
        int table = plain ? 0x2E98A0 : pick >> 8 & 1 ? 0x2E96F0 : 0x2E95E0, nw;
        const char *s;
        good = StepOf(plain ? 0x2E97E0 : 0x2E9930, plain ? 8 : 15, q, pick);
        nq = Form((plain ? P_KIND : P_QUALITY) + good, 0, quality);
        wear = StepOf(table, plain ? 6 : table == 0x2E96F0 ? 10 : 11, w, pick);
        s = Phrase((plain ? P_WEAR_TOOL : table == 0x2E96F0 ? P_WEAR_B : P_WEAR_A) + wear, &nw);
        if (!plain && SameWord(quality, nq, s, nw))
        {
            table = table == 0x2E96F0 ? 0x2E95E0 : 0x2E96F0;
            wear = StepOf(table, table == 0x2E96F0 ? 10 : 11, w, pick);
            s = Phrase((table == 0x2E96F0 ? P_WEAR_B : P_WEAR_A) + wear, &nw);
        }
        if (mark)
        {
            if (l.n && l.s[l.n - 1] != '.' && l.s[l.n - 1] != '!' && l.s[l.n - 1] != '?')
                Add(&l, ".", 1);
            Add(&l, " ", 1);
            if (mark == 'c')
            {
                AddForm(&l, P_IT, gender);
                Add(&l, " ", 1);
            }
            else
            {
                int na;
                const char *a = Phrase((q >= 51) == (w < 51) ? P_AND : P_BUT, &na);
                AddForm(&l, P_MADE, gender);
                Add(&l, " ", 1);
                AddForm(&l, (plain ? P_KIND : P_QUALITY) + good, 1);
                Add(&l, a, na);
            }
            Add(&l, s, nw);
            Add(&l, ".", 1);
        }
        else
        {
            Add(&l, " ", 1);
            Add(&l, quality, nq);
            Add(&l, ", ", 2);
            Add(&l, s, nw);
            Add(&l, ".", 1);
            Add(&l, in.s + rest, n - rest);
        }
    }
    if (l.n)
        l.s[0] = (char)Capital((BYTE)l.s[0]);
    SetText(text, l.s, l.n);
    if (weight && (n = (int)LengthOf(*title)) > 0 && n < 500)
    {
        i = Form(P_WEIGHT + weight - 1, GenderOf(*title), word);
        l.n = 0;
        Add(&l, word, i);
        Add(&l, " ", 1);
        Add(&l, *title, n);
        l.s[0] = (char)Capital((BYTE)l.s[0]);
        l.s[i + 1] = (char)Small((BYTE)l.s[i + 1]);
        SetText(title, l.s, l.n);
    }
}

static int HasRussian(const char *s)
{
    __int64 i, n = LengthOf(s);
    for (i = 0; i < n; i++)
        if (IsRussian((BYTE)s[i]))
            return 1;
    return 0;
}

/* ------------------------------------------------------------------ in place of the game's calls */

static char OnThing(void *library, int id, char **text)
{
    char is = ((ThingFn)GAME(Was[ON_THING]))(library, id, text);
    if (is && g_language == RUSSIAN)
        Translate(text);
    return is;
}

static void OnPower(void *table, char **text, DWORD index)
{
    ((PowerFn)GAME(Was[ON_POWER]))(table, text, index);
    if (g_language == RUSSIAN)
        Translate(text);
}

/* The lines said last, as they were shown and as the game has them: a game together tells them in the language of whoever hears them (eck_roles.c) */
#define SAID 64
#define MOST_SAID 1500
static struct { char *shown, *was; int n, of; char name[2][32]; } g_said[SAID];
static int g_said_next;
static SRWLOCK g_said_lock = SRWLOCK_INIT;

static void OnSay(void *talk, char **text)
{
    static char was[MOST_SAID];     /* (under the lock) */
    BYTE **with = (BYTE **)PTRAT(talk, 0x40);
    int of = *text ? (int)LengthOf(*text) : 0, n, i;
    AcquireSRWLockExclusive(&g_said_lock);
    if (of > 0 && of < MOST_SAID && NetOn())
        memcpy(was, *text, of);
    else
        of = 0;
    if (g_language == RUSSIAN)
        Translate(text);
    ((SayFn)GAME(Was[ON_SAY]))(talk, text);
    n = *text ? (int)LengthOf(*text) : 0;
    if (of && n > 0 && n < MOST_SAID)
    {
        i = g_said_next++ & (SAID - 1);
        free(g_said[i].shown);
        g_said[i].shown = (char *)malloc((size_t)n + of);
        g_said[i].n = g_said[i].shown ? n : 0;
        g_said[i].of = of;
        if (g_said[i].shown)
        {
            memcpy(g_said[i].shown, *text, n);
            g_said[i].was = g_said[i].shown + n;
            memcpy(g_said[i].was, was, of);
        }
        memset(g_said[i].name, 0, sizeof g_said[i].name);
        for (n = 0; with && n < 2 && n < (int)U32AT(talk, 0x38); n++)
            if (with[n] && PTRAT(with[n], 0) == GAME(0x31B4C8) && PTRAT(with[n], 0x10A0))
                memcpy(g_said[i].name[n], PTRAT(with[n], 0x10A0) + 0xC, 31);
    }
    ReleaseSRWLockExclusive(&g_said_lock);
}

int WordsWere(const char *shown, int n, char *was, int most, char *first, char *second)
{
    int i, k, of = 0;
    AcquireSRWLockShared(&g_said_lock);
    for (i = 1; i <= SAID && !of; i++)
    {
        k = (g_said_next - i) & (SAID - 1);
        if (g_said[k].n != n || memcmp(g_said[k].shown, shown, n) || g_said[k].of > most)
            continue;
        of = g_said[k].of;
        memcpy(was, g_said[k].was, of);
        memcpy(first, g_said[k].name[0], 32);
        memcpy(second, g_said[k].name[1], 32);
    }
    ReleaseSRWLockShared(&g_said_lock);
    return of;
}

int WordsHere(const char *was, int n, char *out, int most)
{
    static __int64 room[MOST_SAID / 8 + 3];     /* as the game has a string: its length before it. (The main thread) */
    char *s = (char *)(room + 1), *ru = NULL;
    if (n < 1 || n >= MOST_SAID)
        return 0;
    room[0] = n;
    memcpy(s, was, n);
    s[n] = 0;
    if (WordsRussian())
        ru = RussianFor(s);
    if (ru)
    {
        s = ru;
        n = (int)LengthOf(ru);
    }
    if (n >= most)
        return 0;
    memcpy(out, s, n);
    return n;
}

void WordsText(char **to, const char *s, int n) { SetText(to, s, n); }

static void OnClothes(BYTE *item, char **title, char **text)
{
    if (g_language == RUSSIAN && HasRussian(*text))
        Describe(0, item, title, text);
    else
        ((DescribeFn)GAME(Was[ON_CLOTHES]))(item, title, text);
}

static void OnTool(BYTE *item, char **title, char **text)
{
    if (g_language == RUSSIAN && HasRussian(*text))
        Describe(1, item, title, text);
    else
        ((DescribeFn)GAME(Was[ON_TOOL]))(item, title, text);
}

static char OnName(char **text, DWORD id)
{
    char is = ((TitleFn)GAME(Was[ON_NAME]))(text, id);
    if (is && g_language == RUSSIAN && *text && LengthOf(*text) < 200 && Small((BYTE)**text) != (BYTE)**text)
    {
        char s[200];
        int n = (int)LengthOf(*text);
        memcpy(s, *text, n);
        s[0] = (char)Small((BYTE)s[0]);
        SetText(text, s, n);
    }
    return is;
}

/* ------------------------------------------------------------------ the title font */

static BYTE g_font[0x258];

/* our picture, made by the game's own loader the first time a Russian letter is drawn (in the thread that draws) */
static void *TitlePicture(void)
{
    static int tried;
    if (!tried)
    {
        tried = 1;
        memcpy(g_font, GAME(TITLE_RECORD), sizeof g_font);
        memcpy(g_font + 0x40, g_picture, 16);
        g_font[0x4F] = 0;
        PTRAT(g_font, 0x30) = NULL;
        if (!((FontFn)GAME(0x270C0))(g_font, 0xFFFFFFFF))
            Log("words menu letters: no picture");
    }
    return PTRAT(g_font, 0x30);
}

static float TitleScale(void) { return *(int *)GAME(TITLE_FONT + 8) / (float)*(int *)GAME(TITLE_RECORD + 8); }

static int TitleAdvance(BYTE c, float scale)
{
    int k = g_letter_of[c];
    if (c == ' ')
        return *(int *)GAME(TITLE_FONT + 0x18);
    if (k >= 0)
        return (int)floorf(g_letters[k].advance * scale + 0.5f);
    if (c >= 'A' && c < 'A' + 32)
        return *(short *)GAME(TITLE_FONT + 0x50 + c * 2);
    return *(int *)GAME(TITLE_FONT + 0x18) / 2;
}

static int OursTitle(const char *s)
{
    __int64 i, n = LengthOf(s);
    if (!g_letters)
        return 0;
    for (i = 0; i < n; i++)
        if (IsRussian((BYTE)s[i]))
            return 1;
    return 0;
}

static int OnWide(const char *s)
{
    __int64 i, n = LengthOf(s);
    float scale;
    int wide = 0;
    if (!OursTitle(s))
        return ((WideFn)GAME(Was[ON_WIDE]))(s);
    scale = TitleScale();
    for (i = 0; i < n; i++)
        wide += TitleAdvance((BYTE)s[i], scale);
    return wide - *(int *)GAME(TITLE_FONT + 0x28);
}

static void Quad(float x, float y, float w, float h, float u, float v, float du, float dv)
{
    PairFn picture = (PairFn)GAME(0x1F9A20), screen = (PairFn)GAME(0x1F98E0);
    picture(u, v + dv); screen(x, y - h);
    picture(u, v); screen(x, y);
    picture(u + du, v); screen(x + w, y);
    picture(u + du, v + dv); screen(x + w, y - h);
}

static float OnDraw(float x, float y, const char *s)
{
    __int64 i, n = LengthOf(s);
    float scale, at;
    void *theirs, *ours;
    int part;
    if (!OursTitle(s) || (ours = TitlePicture()) == NULL)
        return ((DrawFn)GAME(Was[ON_DRAW]))(x, y, s);
    theirs = PTRAT(GAME(TITLE_FONT), 0x30);
    scale = TitleScale();
    at = x;
    /* first the letters of our picture, then those of the game's (it hangs a «+» on some items) */
    for (part = 0; part < 2; part++)
    {
        int any = 0;
        at = x - *(int *)GAME(TITLE_FONT + 0x20);
        for (i = 0; i < n; i++)
        {
            BYTE c = (BYTE)s[i];
            int k = g_letter_of[c];
            if ((part == 0 ? k >= 0 : k < 0 && c >= 'A' && c < 'A' + 32) && c != ' ')
            {
                if (!any++)
                {
                    ((BindFn)GAME(0x214310))(part ? theirs : ours);
                    ((PlainFn)GAME(0x1F9840))();
                }
                if (part == 0)
                {
                    int column = g_letters[k].cell % g_columns, row = g_letters[k].cell / g_columns;
                    float du = (float)g_cell_w / g_side, dv = (float)g_cell_h / g_side;
                    /* the game's letters stand 31 of their 128 rows above the lower side, ours <height - foot> */
                    Quad(at - (g_left - 16) * scale, y + (g_cell_h - g_foot - 31) * scale, g_cell_w * scale, g_cell_h * scale, column * du, 1 - (row + 1) * dv, du, dv);
                }
                else
                {
                    int t = c - 'A';
                    Quad(at, y, (float)*(int *)GAME(TITLE_FONT + 8), (float)*(int *)GAME(TITLE_FONT + 0xC), t % 4 * 0.25f, 0.875f - t / 4 * 0.125f, F32AT(GAME(TITLE_FONT), 0),
                         F32AT(GAME(TITLE_FONT), 4));
                }
            }
            at += TitleAdvance(c, scale);
        }
        if (any)
            ((PlainFn)GAME(0x1F9B50))();
    }
    ((BindFn)GAME(0x214310))(theirs);
    return at;
}

/* ------------------------------------------------------------------ the other language */

/* the strings the game has already put somewhere: one step for every eight bytes */
static int Swap(BYTE *from, SIZE_T bytes, int russian)
{
    ULONGLONG *p = (ULONGLONG *)from, *end = (ULONGLONG *)(from + bytes);
    const ULONGLONG low = russian ? (ULONGLONG)GAME(g_en_low) : (ULONGLONG)g_near + 24;
    const ULONGLONG span = russian ? g_en_span : (ULONGLONG)(g_near_end - g_near);
    const int shift = russian ? 3 : 4;
    const WORD *index = russian ? g_en_index : g_ru_index;
    int count = 0;
    for (; p < end; p++)
    {
        ULONGLONG was = *p, v = was - low;
        if (v < span && !(v & ((1u << shift) - 1)))
        {
            WORD k = index[v >> shift];
            if (k && InterlockedCompareExchange64((volatile LONG64 *)p, (LONG64)(russian ? RU(k - 1) : EN(k - 1)), (LONG64)was) == (LONG64)was)
                count++;
        }
    }
    return count;
}

/* the game's data and everything it has asked the system for; only pages that are in memory (a page nobody touched has nothing in it) */
static int SwapEverywhere(int russian)
{
    enum { PAGES = 4096 };
    static PSAPI_WORKING_SET_EX_INFORMATION page[PAGES];
    MEMORY_BASIC_INFORMATION m;
    BYTE *at = NULL;
    int count = Swap(g_table, 30 * 0x68, russian);
    while (VirtualQuery(at, &m, sizeof m) == sizeof m)
    {
        BYTE *base = (BYTE *)m.BaseAddress, *end = base + m.RegionSize;
        int data = m.Type == MEM_PRIVATE && m.Protect == PAGE_READWRITE || m.AllocationBase == (PVOID)g_image && (m.Protect == PAGE_READWRITE || m.Protect == PAGE_WRITECOPY);
        if (m.State == MEM_COMMIT && data && m.AllocationBase != (PVOID)g_near)
        {
            BYTE *p = base;
            while (p < end)
            {
                int n = (int)min((SIZE_T)PAGES, (SIZE_T)(end - p) / 4096), i, k;
                for (i = 0; i < n; i++)
                    page[i].VirtualAddress = p + (SIZE_T)i * 4096;
                if (!K32QueryWorkingSetEx(GetCurrentProcess(), page, n * sizeof page[0]))
                    break;
                for (i = 0; i < n; i = k)
                {
                    for (k = i; k < n && page[k].VirtualAttributes.Valid; k++)
                        ;
                    if (k > i)
                    {
                        __try
                        {
                            count += Swap(p + (SIZE_T)i * 4096, (SIZE_T)(k - i) * 4096, russian);
                        }
                        __except (EXCEPTION_EXECUTE_HANDLER)
                        {
                            /* given back meanwhile */
                        }
                    }
                    else
                        k = i + 1;
                }
                p += (SIZE_T)n * 4096;
            }
        }
        if (end <= at)
            break;
        at = end;
    }
    return count;
}

static void WriteChoice(void)
{
    HANDLE f = CreateFileW(g_choice, GENERIC_WRITE, 0, NULL, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, NULL);
    DWORD n;
    if (f == INVALID_HANDLE_VALUE)
        return;
    WriteFile(f, g_language == RUSSIAN ? "ru" : "en", 2, &n, NULL);
    CloseHandle(f);
}

static int ReadChoice(int usual)
{
    HANDLE f = CreateFileW(g_choice, GENERIC_READ, FILE_SHARE_READ, NULL, OPEN_EXISTING, 0, NULL);
    char s[2] = {0, 0};
    DWORD n = 0;
    if (f == INVALID_HANDLE_VALUE)
        return usual;
    ReadFile(f, s, 2, &n, NULL);
    CloseHandle(f);
    return n == 2 && s[0] == 'e' && s[1] == 'n' ? ENGLISH : n == 2 && s[0] == 'r' && s[1] == 'u' ? RUSSIAN : usual;
}

/* in the main thread */
static void Speak(int language)
{
    LARGE_INTEGER a, b, f;
    int russian = language == RUSSIAN, found, before = g_language;
    DWORD i, k, old;
    BYTE *text = GAME(0x1000);
    if (language == g_language)
        return;
    QueryPerformanceCounter(&a);
    /* the whole code at once: a thousand places */
    if (!VirtualProtect(text, 0x2A9000, PAGE_EXECUTE_READWRITE, &old))
    {
        Log("words code=locked");
        return;
    }
    for (k = 0; k < g_head->places; k++)
    {
        BYTE *at = GAME(g_places[k].rva);
        char *to;
        if (g_owner[k] == NOBODY)
            continue;
        to = russian ? RU(g_owner[k]) : EN(g_owner[k]);
        if (!g_places[k].pointer)
            *(volatile int *)at = (int)((BYTE *)to - (at + 4));
        else if (*(char **)at != to)
        {
            DWORD was;
            if (VirtualProtect(at, 8, PAGE_READWRITE, &was))
            {
                *(char *volatile *)at = to;
                VirtualProtect(at, 8, was, &was);
            }
        }
    }
    for (k = 0; g_no_manual && k < (DWORD)MOVED; k++)
        for (i = 0; i < g_head->constants; i++)
            if (g_constants[i].rva == Moved[k].constant)
                *(volatile int *)GAME(Moved[k].place) = (int)((BYTE *)(russian ? RU(i) : EN(i)) - GAME(Moved[k].place + 4));
    VirtualProtect(text, 0x2A9000, old, &old);
    FlushInstructionCache(GetCurrentProcess(), text, 0x2A9000);
    for (i = 0; i < g_head->names; i++)
        Put(g_names[i].rva, russian ? g_names[i].russian : g_name_en[i], 16);
    InterlockedExchange(&g_language, language);
    /* (at the start nothing Russian of ours can be anywhere yet) */
    found = before || russian ? SwapEverywhere(russian) : 0;
    /* the menu keeps how wide its words are */
    if (PTRAT(GAME(MENU_A), 0))
        ((MenuFn)GAME(0x128450))(PTRAT(GAME(MENU_A), 0));
    if (PTRAT(GAME(MENU_B), 0))
        ((MenuFn)GAME(0x128450))(PTRAT(GAME(MENU_B), 0));
    QueryPerformanceCounter(&b);
    QueryPerformanceFrequency(&f);
    Log("words %s found=%d ms=%d", russian ? "ru" : "en", found, (int)((b.QuadPart - a.QuadPart) * 1000 / f.QuadPart));
}

/* ------------------------------------------------------------------ the settings' window */

#define ID_RUSSIAN 0x71
#define ID_ENGLISH 0x72

static void Box(BYTE *form, WORD id, int on)
{
    BYTE *c = ((ControlFn)GAME(0x2DA80))(form, id);
    if (c && *(WORD *)(c + 2) == id)
        U32AT(c, 0x1C) = on ? U32AT(c, 0x1C) | 0x60 : U32AT(c, 0x1C) & ~0x60u;
}

static void Boxes(BYTE *form)
{
    Box(form, ID_RUSSIAN, g_language == RUSSIAN);
    Box(form, ID_ENGLISH, g_language == ENGLISH);
}

static void OnStates(BYTE *form)
{
    ((FormFn)GAME(Was[ON_STATES]))(form);
    Boxes(form);
}

static void Choose(BYTE *control, int language)
{
    BYTE *form = PTRAT(control, 0x20);
    if (g_language != language)
    {
        Speak(language);
        WriteChoice();
    }
    Boxes(form);
}

static void OnRussian(BYTE *control) { Choose(control, RUSSIAN); }
static void OnEnglish(BYTE *control) { Choose(control, ENGLISH); }

/* one more row in the settings: the game's 27 controls and ours */
static int Settings(void)
{
    const DWORD high = 0x1D;
    BYTE *e;
    int to, i;
    memcpy(g_table, GAME(0x2B2EA0), 27 * 0x68);
    /* a word as «HW antialiasing: », then two boxes as «Window mode» */
    e = g_table + 27 * 0x68;
    memcpy(e, g_table + 20 * 0x68, 0x68);
    if (*(WORD *)e != 5 || *(WORD *)(g_table + 24 * 0x68) != 2 || !ChangesRight(Room, ROOM))
        return 0;
    *(short *)(e + 4) = 16;
    *(WORD *)(e + 6) = 0x8008;
    PTRAT(e, 0x10) = g_near + g_say_language;
    memcpy(e + 0x68, g_table + 24 * 0x68, 0x68);
    memcpy(e + 0xD0, g_table + 24 * 0x68, 0x68);
    e += 0x68;
    *(WORD *)(e + 2) = ID_RUSSIAN;
    *(short *)(e + 4) = 168;
    *(WORD *)(e + 6) = 0x8000;
    PTRAT(e, 0x10) = g_near + g_say_russian;
    PTRAT(e, 0x28) = (BYTE *)OnRussian;
    e += 0x68;
    *(WORD *)(e + 2) = ID_ENGLISH;
    *(short *)(e + 4) = 290;
    *(WORD *)(e + 6) = 0x8000;
    PTRAT(e, 0x10) = g_near + g_say_english;
    PTRAT(e, 0x28) = (BYTE *)OnEnglish;
    to = (int)(g_table - GAME(0xA95CE + 7));
    for (i = 0; i < ROOM; i++)
        Put(Room[i].rva, Room[i].ours, Room[i].length);
    return Put(0xA95CE + 3, &to, 4) && Put(0xA95DB + 2, &high, 4);
}

/* ------------------------------------------------------------------ the way in */

/* in the main thread, which is the one that draws */
static char Begin(void *data)
{
    void *const ours[OURS] = {(void *)OnThing, (void *)OnPower, (void *)OnSay, (void *)OnClothes, (void *)OnTool, (void *)OnName, (void *)OnWide, (void *)OnDraw, (void *)OnStates};
    BYTE *page = (BYTE *)data;
    DWORD old;
    int i;
    for (i = 0; i < OURS; i++)
    {
        /* mov rax, ours; jmp rax */
        BYTE *p = page + i * 16;
        p[0] = 0x48;
        p[1] = 0xB8;
        memcpy(p + 2, &ours[i], 8);
        p[10] = 0xFF;
        p[11] = 0xE0;
    }
    VirtualProtect(page, 0x1000, PAGE_EXECUTE_READ, &old);
    for (i = 0; i < (int)g_head->names; i++)
        memcpy(g_name_en[i], GAME(g_names[i].rva), 16);
    for (i = 0; i < CALLS; i++)
    {
        BYTE *at = GAME(Calls[i].rva);
        int to = (int)(page + Calls[i].ours * 16 - (at + 5));
        if (!Put(Calls[i].rva + 1, &to, 4))
        {
            Log("words off call=%lX", Calls[i].rva);
            return 0;
        }
    }
    if (!Settings())
        Log("words settings=no");
    g_no_manual = ChangesRight(Manual, MANUAL);
    for (i = 0; g_no_manual && i < MANUAL; i++)
        Put(Manual[i].rva, Manual[i].ours, Manual[i].length);
    InterlockedExchange(&g_words_on, 1);
    Log("words on constants=%lu places=%lu names=%lu texts=%lu manual=%d", g_head->constants, g_head->places, g_head->names, g_head->texts, !g_no_manual);
    /* (the way to Russian also turns the operands of the menu; for English they are turned here) */
    g_language = 0;
    Speak(ReadChoice(g_head->language == ENGLISH ? ENGLISH : RUSSIAN));
    /* a menu that has been made already is made again, without «Manual» */
    if (g_no_manual && PTRAT(GAME(MENU_A), 0) && (U32AT(PTRAT(GAME(MENU_A), 0), 0x208) == 0 || U32AT(PTRAT(GAME(MENU_A), 0), 0x208) == 2))
        ((MenuOfFn)GAME(0x122C40))((int)U32AT(PTRAT(GAME(MENU_A), 0), 0x208));
    return 0;
}

void WordsStart(BYTE *image, const wchar_t *dir)
{
    BYTE *page;
    int wrong;
    (void)image;
    if (!Load(dir))
        return;
    _snwprintf_s(g_choice, MAX_PATH, _TRUNCATE, L"%s\\Userdata\\eck_language.txt", dir);
    if (!PlacesRight(g_image, Places, sizeof Places / sizeof Places[0], "words"))
        return;
    g_owner = (WORD *)HeapAlloc(GetProcessHeap(), HEAP_ZERO_MEMORY, (g_head->places + 1) * 2);
    if (!g_owner)
        return;
    if ((wrong = Different()) != 0)
    {
        Log("words off differs=%d (another build or a translation of its own)", wrong);
        return;
    }
    if (!MakeStrings() || !QueuesReady() || (page = NearPage()) == NULL)
    {
        Log("words off memory-or-places");
        return;
    }
    ((QueueFn)GAME(0x1A890))(GAME(MAIN_QUEUE), Begin, page);
}
