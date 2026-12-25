/*
 * The character the player begins a new story with, as the project has it (0.9.61): what he wears, holds and carries, his powers and what he has
 * learned; in the kit's test copy also his body, race and name — a player of a mod makes those himself.
 *
 * Nothing here happens without the file eck_hero.bin next to the exe — or eck_body.txt, by which he begins with another body — and nothing on another
 * build: the places are compared first.
 *
 * The file holds a character record as the game's own files have them (0xCDAC07). A new story (FUN_100126050) takes the record its player has made, puts
 * it among the characters of the game, gives him his roles and the letter in his bag, and makes his body. Ours is read into it by the game's own reader
 * (FUN_100115450) where he is put among them: what the game gives him comes after and stays.
 *
 * The game clears the race of its player wherever his body is made (FUN_100182120) and in a loaded game (FUN_10017f230): it stays when the project's is
 * not a human.
 *
 * The research: research/evidence/hero_report.md.
 */
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <stdio.h>
#include <string.h>
#include "eck_game.h"

#define FILE_MAGIC 0x31524845u /* EHR1 */
#define WITH_LOOK 1            /* his body, race and name too */
#define RECORD_TYPE 0xCDAC07u
#define BEGINNING 0x4EFFB0     /* which story: 0 — the one the menu offers */
#define HERO 0x4F0890          /* the record of the player's character */
#define MOST 0x10000

static const Site Places[] = {
    {"Reader", 0x115450, 24, "53 57 56 41 54 41 55 41 56 41 57 48 8D 64 24 B0 48 89 4C 24 40 48 89 D3"},
    {"Adds", 0x1B9FA0, 24, "55 48 89 E5 48 8D 64 24 A0 48 89 4D E8 89 55 F8 4C 89 45 F0 C6 45 E4 00"},
    {"Actor", 0x182120, 24, "48 8D 64 24 D8 48 8B 11 81 62 54 FF 00 FF FF 48 83 3D 19 D2 36 00 00 74"},
    {"Covers", 0x112540, 24, "53 57 56 41 54 41 55 48 8D 64 24 E0 48 89 CB 8B 43 54 25 00 FF 00 00 0F"},
    {"AddsCall", 0x126148, 28, "4C 8B 05 41 A7 3C 00 48 8B 0D 2A 3D 44 00 31 D2 E8 43 3E 09 00 48 8B 05 2C A7 3C 00"},
    {"ActorCall", 0x126378, 16, "35 37 00 E8 A0 BD 05 00 31 D2 48 8D 0D 5F DF 1E"},
    {"RaceMade", 0x182128, 7, "81 62 54 FF 00 FF FF"},
    {"RaceLoaded", 0x17F48E, 7, "81 62 54 FF 00 FF FF"},
};

typedef struct
{
    DWORD magic, flags;
    float capacity; /* how much of the powers he can hold at a time: the game gives everybody four */
    DWORD size;
} Head;

/* what the game's reader reads from: +8 the bytes, +0x10 how many, +0x20 where it is */
typedef struct
{
    void *table;
    BYTE *data;
    DWORD size, room, flags, rest;
    BYTE *at;
} Stream;

static Head g_head;
static BYTE *g_record;
static int g_ours, g_dressed;   /* the project has a character of its own; he has just been put on */

static int Load(const wchar_t *dir)
{
    wchar_t path[MAX_PATH];
    HANDLE f;
    DWORD got = 0;
    int ok;
    _snwprintf_s(path, MAX_PATH, _TRUNCATE, L"%s\\eck_hero.bin", dir);
    f = CreateFileW(path, GENERIC_READ, FILE_SHARE_READ, NULL, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, NULL);
    if (f == INVALID_HANDLE_VALUE)
        return 0;
    ok = ReadFile(f, &g_head, sizeof g_head, &got, NULL) && got == sizeof g_head && g_head.magic == FILE_MAGIC && g_head.size >= 144 && g_head.size <= MOST &&
         (g_record = (BYTE *)HeapAlloc(GetProcessHeap(), HEAP_ZERO_MEMORY, g_head.size)) != NULL &&
         ReadFile(f, g_record, g_head.size, &got, NULL) && got == g_head.size && U32AT(g_record, 0) == RECORD_TYPE && U32AT(g_record, 4) == g_head.size - 8;
    CloseHandle(f);
    if (!ok)
        Log("hero off file=bad");
    return ok;
}

static void Dress(BYTE *record)
{
    BYTE head[0x54], middle[0x30], skills[0x30];
    DWORD nature = U32AT(record, 0x180);
    Stream s;
    memcpy(head, record + 0x0C, sizeof head);
    memcpy(middle, record + 0x90, sizeof middle);
    memcpy(skills, record + 0xC0, sizeof skills);
    /* a record without powers has no part of them: the reader would leave those the game has given */
    U32AT(record, 0x188) = 0;
    PTRAT(record, 0x190) = NULL;
    memset(record + 0x198, 0, 0x28);
    memset(&s, 0, sizeof s);
    s.data = s.at = g_record;
    s.size = s.room = g_head.size;
    s.flags = 0x38;
    if (!((char (*)(BYTE *, Stream *))GAME(0x115450))(record, &s))
        Log("hero not read");
    if (!(g_head.flags & WITH_LOOK))
    {
        int k, any = 0;
        /* name, build, colours, hair, voice, sex and race; rot, the marks after it, what he has lived through */
        memcpy(record + 0x0C, head, sizeof head);
        memcpy(record + 0x90, middle, sizeof middle);
        for (k = 0; k < 6; k++)
            any |= U32AT(record, 0xC0 + k * 8) != 0;
        if (!any)
            memcpy(record + 0xC0, skills, sizeof skills);
        U32AT(record, 0x180) = nature;
    }
    /* a human goes nowhere without anything about the loins: the game sees to it itself */
    ((void (*)(BYTE *))GAME(0x112540))(record);
    g_dressed = 1;
    Log("hero wears=%u hands=%X %X carries=%u powers=%u race=%u look=%u", U32AT(record, 0x84), U32AT(record, 0x64), U32AT(record, 0x6C), U32AT(record, 0xF0),
        U32AT(record, 0x188), ((U32AT(record, 0x54) >> 8) & 0xFF) + 1, g_head.flags & WITH_LOOK);
}

/* in place of the call that puts him among the characters of the game */
static DWORD Adds(BYTE *all, DWORD id, BYTE *record)
{
    if (record && !U32AT(GAME(BEGINNING), 0))
        __try
        {
            if (g_ours)
                Dress(record);
            /* his body grows in the project's game: he begins it with the one it begins with (eck_body.c) */
            BodyBegins(record);
        }
        __except (EXCEPTION_EXECUTE_HANDLER)
        {
            Log("hero fault");
        }
    return ((DWORD (*)(BYTE *, DWORD, BYTE *))GAME(0x1B9FA0))(all, id, record);
}

/* in place of the call that makes his body: the game has just given him its four */
static void Actor(BYTE *what)
{
    BYTE *record = PTRAT(GAME(HERO), 0);
    if (g_dressed && record && g_head.capacity > F32AT(record, 0x1C0))
        F32AT(record, 0x1C0) = g_head.capacity;
    g_dressed = 0;
    ((void (*)(BYTE *))GAME(0x182120))(what);
}

static int Put(BYTE *at, const void *bytes, int n)
{
    DWORD old;
    if (!VirtualProtect(at, n, PAGE_EXECUTE_READWRITE, &old))
        return 0;
    memcpy(at, bytes, n);
    VirtualProtect(at, n, old, &old);
    FlushInstructionCache(GetCurrentProcess(), at, n);
    return 1;
}

/* at once, not from the game's queue: a copy that goes straight into the game begins its story before it takes anything out of it. Nobody is in these
   functions while the game starts */
void HeroStart(BYTE *image, const wchar_t *dir)
{
    static const DWORD calls[2] = {0x126158, 0x12637B};
    void *const ours[2] = {(void *)Adds, (void *)Actor};
    BYTE *page;
    DWORD old;
    int i;
    g_ours = Load(dir);
    if ((!g_ours && !BodyBeginning()) || !PlacesRight(image, Places, sizeof Places / sizeof Places[0], "hero"))
        return;
    if ((page = NearPage()) == NULL)
    {
        Log("hero off page=none");
        return;
    }
    for (i = 0; i < 2; i++)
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
    for (i = 0; i < 2; i++)
    {
        int way = (int)(page + i * 16 - (GAME(calls[i]) + 5));
        if (!Put(GAME(calls[i]) + 1, &way, 4))
        {
            Log("hero off call=%lX", calls[i]);
            return;
        }
    }
    if (g_ours && (g_head.flags & WITH_LOOK) && (U32AT(g_record, 92) & 0xFF00))
    {
        static const DWORD all = 0xFFFFFFFF;
        /* and [rdx+54h], FFFF00FFh: nothing is cleared */
        if (!Put(GAME(0x182128) + 3, &all, 4) || !Put(GAME(0x17F48E) + 3, &all, 4))
            Log("hero race stays human");
    }
    Log("hero on size=%u look=%u", g_head.size, g_head.flags & WITH_LOOK);
}
