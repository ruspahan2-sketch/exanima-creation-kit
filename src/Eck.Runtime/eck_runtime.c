/*
 * ECK runtime module (spec §14): eck_runtime.dll, loaded by the kit into the game it starts from its test copy.
 *
 * - The kit loads it (LoadLibraryW in a thread of the started game) only when the copy is the kit's own and the option
 *   is on; nothing is put in place of a system or game library, and the game started any other way never sees it.
 * - It does anything only next to a kit copy marker (.eck-playtest / .eck-mod-copy) and only after the code at four
 *   places of Exanima.exe is byte for byte the code of V 0.9.5.2g (the places that hold the addresses it reads).
 *   Any difference: it writes why into the log and does nothing more (safe off, spec §14).
 * - By itself it never writes into the game's memory: every 200 ms it reads the player's character (var.PlayerPtr = image +
 *   0x4F0830) and its position (+0xB34, level units = cm, the editor's coordinates) and writes them into
 *   Userdata\eck_runtime.log of the test copy, which the editor reads while the game runs.
 * - With a file of the project's own abilities next to the exe (eck_abilities.txt) it runs them: eck_abilities.c, which has its own list
 *   of places of the code to compare first.
 *
 * Log lines: "<seconds> eck-runtime 3", "<s> on sites=4" or "<s> off site=<name> rva=<hex> reason=<why>" + "<s> off
 * other-build", then "<s> pos <x> <y> <z>" (a move of 1 cm or more, else the same again every 5 s), "<s> player none"
 * (no character: menus, loading), "<s> stop".
 */
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <math.h>
#include <stdio.h>
#include <string.h>
#include "eck_game.h"
#include "eck_sky.h"
#include "eck_ground.h"
#include "eck_mend.h"
#include "eck_ceiling.h"
#include "eck_open.h"
#include "eck_hill.h"
#include "eck_fast.h"
#include "eck_hide.h"
#include "eck_shade.h"
#include "eck_far.h"
#include "eck_air.h"
#include "eck_skin.h"
#include "eck_water.h"
#include "eck_trade.h"
#include "eck_slots.h"
#include "eck_mods.h"
#include "eck_menu.h"
#include "eck_skills.h"

#define ECK_RUNTIME_VERSION 3

/* the module's version (the kit checks it before loading the file into the game) */
__declspec(dllexport) int EckRuntimeVersion(void)
{
    return ECK_RUNTIME_VERSION;
}

/* ------------------------------------------------------------------ the log */

static HANDLE g_log = INVALID_HANDLE_VALUE;

void Log(const char *fmt, ...)
{
    char line[512];
    int n;
    va_list args;
    DWORD written;
    if (g_log == INVALID_HANDLE_VALUE)
        return;
    n = _snprintf_s(line, sizeof line, _TRUNCATE, "%.3f ", GetTickCount64() / 1000.0);
    va_start(args, fmt);
    n += _vsnprintf_s(line + n, sizeof line - n, _TRUNCATE, fmt, args);
    va_end(args);
    if (n < 0 || n > (int)sizeof line - 3)
        n = (int)sizeof line - 3;
    line[n++] = '\r';
    line[n++] = '\n';
    WriteFile(g_log, line, n, &written, NULL);
}

/* ------------------------------------------------------------------ the checked places of the game's code */

/* Patterns of the Hearth Loader address library (MIT) for 0.9.5.2; every one found exactly once in V 0.9.5.2g
   (work/trig/find_sites.py). Our own displacement bytes are part of the check: the addresses read below come from them. */
static const Site Sites[] = {
    {"PlayerPtr", 0xAA69B, 14, "90 48 3B 1D 8D 61 44 00 0F 85 ?? ?? ?? ??"},       /* cmp rbx, [rip -> 0x4F0830] */
    {"CharPtr", 0x10D838, 16, "4C 8D 44 02 FF 48 8B 15 4C 30 3E 00 48 8D 4D E0"},   /* mov rdx, [rip -> 0x4F0890] */
    {"Pos", 0x90C7A, 25, "48 8B 90 60 01 00 00 48 8B 82 34 0B 00 00 48 89 44 24 28 8B 82 3C 0B 00 00"},
    {"Def", 0x960C9, 29, "75 15 48 8B 83 60 01 00 00 48 8B 88 A0 10 00 00 E8 ?? ?? ?? ?? 66 90 8B 83 80 01 00 00"},
};

#define PLAYER_PTR_RVA 0x4F0830
#define POS_OFFSET 0xB34

static int Hex(char c)
{
    return c >= '0' && c <= '9' ? c - '0' : c >= 'A' && c <= 'F' ? c - 'A' + 10 : c >= 'a' && c <= 'f' ? c - 'a' + 10 : -1;
}

/* The code of the game as it was when the module came, before anything of it was led away: whatever begins later (the network, out of the first menu) compares its places with this, and not with what
   the module itself has made of them meanwhile. (0.9.79 and 0.9.80 compared with the live code: a mend had taken one place the things of a game together ask for, so they were off, and nobody was told) */
static BYTE *g_code;
static DWORD g_code_from, g_code_size;

static void KeepCode(const BYTE *image)
{
    __try
    {
        const IMAGE_NT_HEADERS *nt = (const IMAGE_NT_HEADERS *)(image + ((const IMAGE_DOS_HEADER *)image)->e_lfanew);
        const IMAGE_SECTION_HEADER *s = IMAGE_FIRST_SECTION(nt);
        int i;
        for (i = 0; i < nt->FileHeader.NumberOfSections && !(s[i].Characteristics & IMAGE_SCN_MEM_EXECUTE); i++)
            ;
        if (i == nt->FileHeader.NumberOfSections)
            return;
        g_code_from = s[i].VirtualAddress;
        g_code_size = s[i].Misc.VirtualSize;
        g_code = (BYTE *)VirtualAlloc(NULL, g_code_size, MEM_RESERVE | MEM_COMMIT, PAGE_READWRITE);
        if (g_code)
            memcpy(g_code, image + g_code_from, g_code_size);
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        g_code = NULL;
    }
}

static const BYTE *CodeWas(const BYTE *image, DWORD rva, int length)
{
    return g_code && rva >= g_code_from && rva + length <= g_code_from + g_code_size ? g_code + (rva - g_code_from) : image + rva;
}

int SiteMatches(const BYTE *image, const Site *s)
{
    const char *p = s->bytes;
    int i;
    __try
    {
        const BYTE *was = CodeWas(image, s->rva, s->length);
        for (i = 0; i < s->length; i++, p += 3)
        {
            if (p[0] == '?')
                continue;
            if (was[i] != (BYTE)(Hex(p[0]) * 16 + Hex(p[1])))
                return 0;
        }
        return 1;
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        return -1;
    }
}

/* ------------------------------------------------------------------ for the parts that work inside the game */

BYTE *g_image;

int PlacesRight(const BYTE *image, const Site *places, int count, const char *what)
{
    int i, ok = 1;
    for (i = 0; i < count; i++)
    {
        int m = SiteMatches(image, &places[i]);
        if (m != 1)
        {
            Log("%s off site=%s rva=%lX reason=%s", what, places[i].name, places[i].rva, m == 0 ? "bytes-differ" : "not-readable");
            ok = 0;
        }
    }
    return ok;
}

/* The game makes its queues as it comes up. (Till 0.9.84 half a minute was waited. SEEN beside a program that took the whole processor: it took longer, and the part whose turn it was, the Russian words, was off till the
   next start. It may as well have been the network. The thread that waits is the module's own, and nothing else is kept waiting by it) */
int QueuesReady(void)
{
    ULONGLONG since = GetTickCount64();
    while ((!PTRAT(GAME(MAIN_QUEUE), QUEUE_LOCK) || !PTRAT(GAME(SIM_QUEUE), QUEUE_LOCK)) && GetTickCount64() - since < COMES_UP)
        Sleep(100);
    return PTRAT(GAME(MAIN_QUEUE), QUEUE_LOCK) && PTRAT(GAME(SIM_QUEUE), QUEUE_LOCK);
}

/* one thread makes the steps of all worlds in turn, and with the bag open there are two of them: what is asked between the steps is the clock of the one that has
   made a step last (seen: the timers of the abilities jumped while the bag was open, up to 0.9.63) */
DWORD SimNow(void)
{
    __try
    {
        BYTE *who = PTRAT(GAME(PLAYER), 0), *scene = who ? SceneOf(who) : NULL, *list = PTRAT(GAME(WORLDS), 0x10);
        int n = *(int *)GAME(WORLDS), i;
        for (i = 0; scene && list && i < n && i < 16; i++)
        {
            BYTE *world = PTRAT(list, i * 8);
            if (world && PTRAT(world, 0x48) == scene)
                return *(volatile DWORD *)(world + 0x54);
        }
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
    }
    return *(volatile DWORD *)GAME(SIM_CLOCK);
}

static volatile LONG g_level_anew;

void LevelAnew(void) { InterlockedExchange(&g_level_anew, 1); }

/* The level the player is in, as a number that is another one after every change; 0 — there is none. Its address alone does not tell: the scene of the new level may lie where that of the old
   one was (SEEN: exanima01 -> exanima02, one start in ten). For the thread of the world's steps */
DWORD LevelNow(BYTE *scene)
{
    static BYTE *was, *first;
    static DWORD locale, clock, number;
    DWORD now = SimNow(), here = *(volatile DWORD *)GAME(LOCALE);
    BYTE *one = NULL;
    __try
    {
        one = scene ? PTRAT(PTRAT(scene, 0x3C8), 0) : NULL;
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
    }
    if (scene != was || one != first || here != locale || now + 2000 < clock || InterlockedExchange(&g_level_anew, 0))
        number += 1 + !(number + 1);
    was = scene;
    first = one;
    locale = here;
    clock = now;
    return scene ? number : 0;
}

BYTE *NearPage(void) { return NearBlock(0x1000); }

/* the functions that are led away already: whoever comes second stands before the first, whose way in is the game's own for him */
static struct { DWORD rva; BYTE *page; } g_detours[MOST_DETOURS];
static int g_detour_count;
static SRWLOCK g_detour_lock = SRWLOCK_INIT;

/* the first bytes of a function of the game (whole instructions, five or more, none of which speaks of its own place) go to a page near by and on from there into the rest of it; in their
   place stands a jump to ours. What it gives is what ours calls for the game's own; NULL — nothing is changed */
void *Detour(DWORD rva, int bytes, void *ours)
{
    BYTE *at = GAME(rva), *page, *before = NULL, whole[8];
    DWORD old;
    int way, i;
    if (bytes < 5 || bytes > 32 || (rva & 7))
        return NULL;
    AcquireSRWLockExclusive(&g_detour_lock);
    for (i = 0; i < g_detour_count; i++)
        if (g_detours[i].rva == rva)
            before = g_detours[i].page;
    page = NearPage();
    if (!page || g_detour_count == MOST_DETOURS || (!before && memcmp(at, CodeWas(g_image, rva, bytes), bytes)))
    {
        /* (somebody else has changed it: what stands there now cannot be carried to another place) */
        ReleaseSRWLockExclusive(&g_detour_lock);
        Log("detour off at=%lX page=%d", rva, page != NULL);
        return NULL;
    }
    /* mov rax, ours; jmp rax */
    page[0] = 0x48;
    page[1] = 0xB8;
    memcpy(page + 2, &ours, 8);
    page[10] = 0xFF;
    page[11] = 0xE0;
    /* what stood there; jmp [the rest] */
    memcpy(page + 16, at, bytes);
    page[16 + bytes] = 0xFF;
    page[17 + bytes] = 0x25;
    memset(page + 18 + bytes, 0, 4);
    at += bytes;
    memcpy(page + 22 + bytes, &at, 8);
    at -= bytes;
    if (!VirtualProtect(page, 0x1000, PAGE_EXECUTE_READ, &old) || !VirtualProtect(at, 8, PAGE_EXECUTE_READWRITE, &old))
    {
        ReleaseSRWLockExclusive(&g_detour_lock);
        return NULL;
    }
    way = (int)(page - (at + 5));
    memcpy(whole, at, 8);
    whole[0] = 0xE9;
    memcpy(whole + 1, &way, 4);
    /* at once: another thread may be about to begin it */
    InterlockedExchange64((volatile LONG64 *)at, *(LONG64 *)whole);
    VirtualProtect(at, 8, old, &old);
    FlushInstructionCache(GetCurrentProcess(), at, 8);
    g_detours[g_detour_count].rva = rva;
    g_detours[g_detour_count++].page = page;
    ReleaseSRWLockExclusive(&g_detour_lock);
    return before ? before : page + 16;
}

int Detours(void) { return g_detour_count; }

static BYTE *Beside(SIZE_T size)
{
    BYTE *at = (BYTE *)(((ULONG_PTR)g_image + 0x1000000) & ~(ULONG_PTR)0xFFFF);
    int i;
    for (i = 0; i < 0x7000; i++, at += 0x10000)
    {
        BYTE *p = (BYTE *)VirtualAlloc(at, size, MEM_RESERVE | MEM_COMMIT, PAGE_READWRITE);
        if (p)
            return p;
    }
    return NULL;
}

/* Out of a piece that is put aside at the very first call, before there is a level: a large one (the island, 0.9.75) takes the whole gigabyte after the program for itself, and whatever led its functions
   away after that — the views do, four seconds later — found no place any more (SEEN: error 487, now and then no views at all) */
#define POOL 0x200000
BYTE *NearBlock(SIZE_T size)
{
    static SRWLOCK lock = SRWLOCK_INIT;
    static BYTE *pool;
    static SIZE_T used;
    BYTE *p = NULL;
    size = (size + 0xFFF) & ~(SIZE_T)0xFFF;
    AcquireSRWLockExclusive(&lock);
    if (!pool)
        pool = Beside(POOL);
    if (pool && used + size <= POOL)
    {
        p = pool + used;
        used += size;
    }
    ReleaseSRWLockExclusive(&lock);
    return p ? p : Beside(size);
}

/* ------------------------------------------------------------------ reading the player */

static int ReadPtr(const BYTE *at, BYTE **out)
{
    __try
    {
        *out = *(BYTE *const *)at;
        return 1;
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        *out = NULL;
        return 0;
    }
}

/* 1 = three finite floats */
static int ReadVec(const BYTE *at, float v[3])
{
    __try
    {
        int i;
        memcpy(v, at, 12);
        for (i = 0; i < 3; i++)
        {
            if (!(v[i] == v[i]) || v[i] > 1e7f || v[i] < -1e7f)
                return 0;
        }
        return 1;
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        return 0;
    }
}

/* 0 — not a kit copy, 1 — a test copy, 2 — a player's copy with mods */
static int MarkerNextToExe(const wchar_t *dir)
{
    wchar_t path[MAX_PATH];
    static const wchar_t *markers[] = {L".eck-playtest", L".eck-mod-copy"};
    int i;
    for (i = 0; i < 2; i++)
    {
        _snwprintf_s(path, MAX_PATH, _TRUNCATE, L"%s\\%s", dir, markers[i]);
        if (GetFileAttributesW(path) != INVALID_FILE_ATTRIBUTES)
            return i + 1;
    }
    return 0;
}

static DWORD WINAPI Worker(LPVOID param)
{
    wchar_t dir[MAX_PATH], path[MAX_PATH], *slash;
    const BYTE *image = (const BYTE *)GetModuleHandleW(NULL);
    int i, ok = 1, had = -1, copy;
    ULONGLONG start, last = 0;
    float prev[3] = {0, 0, 0};
    (void)param;

    if (!GetModuleFileNameW(NULL, dir, MAX_PATH) || !(slash = wcsrchr(dir, L'\\')))
        return 0;
    *slash = 0;
    /* not in a kit copy: nothing at all (not even the log) */
    if ((copy = MarkerNextToExe(dir)) == 0)
        return 0;
    _snwprintf_s(path, MAX_PATH, _TRUNCATE, L"%s\\Userdata", dir);
    CreateDirectoryW(path, NULL);
    _snwprintf_s(path, MAX_PATH, _TRUNCATE, L"%s\\Userdata\\eck_runtime.log", dir);
    g_log = CreateFileW(path, GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_DELETE, NULL, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, NULL);
    if (g_log == INVALID_HANDLE_VALUE)
        return 0;
    Log("eck-runtime %d", ECK_RUNTIME_VERSION);
    KeepCode(image);

    for (i = 0; i < (int)(sizeof Sites / sizeof Sites[0]); i++)
    {
        int m = SiteMatches(image, &Sites[i]);
        if (m != 1)
        {
            Log("off site=%s rva=%lX reason=%s", Sites[i].name, Sites[i].rva, m == 0 ? "bytes-differ" : "not-readable");
            ok = 0;
        }
    }
    if (!ok)
    {
        Log("off other-build");
        CloseHandle(g_log);
        g_log = INVALID_HANDLE_VALUE;
        return 0;
    }
    Log("on sites=%d", (int)(sizeof Sites / sizeof Sites[0]));
    g_image = (BYTE *)image;
    ModsStart(dir);
    FastStart((BYTE *)image, dir);
    SkinStart((BYTE *)image, dir);
    NetLoad((BYTE *)image, dir);
    BodyLoad((BYTE *)image, dir);
    HeroStart((BYTE *)image, dir);
    OpenStart((BYTE *)image, dir);
    HillStart((BYTE *)image);
    CeilingStart((BYTE *)image);
    WordsStart((BYTE *)image, dir);
    SkyStart((BYTE *)image, dir);
    GroundStart((BYTE *)image);
    WaterStart((BYTE *)image, dir);
    BodyStart();
    PlayStart((BYTE *)image, dir, AbilitiesStart((BYTE *)image, dir));
    AirStart((BYTE *)image);
    TradeStart((BYTE *)image, dir);
    NetStart((BYTE *)image, dir);
    MenusStart((BYTE *)image, dir);
    SlotsStart((BYTE *)image, dir);
    SkillsStart((BYTE *)image, dir);
    MendStart((BYTE *)image);
    OpenLate((BYTE *)image);
    FastLate((BYTE *)image);
    HideStart((BYTE *)image);
    CeilingLate();
    ShadeStart((BYTE *)image);
    FarStart((BYTE *)image);

    start = GetTickCount64();
    /* the game runs for minutes in a test; after 4 hours the log stops growing */
    while (GetTickCount64() - start < 4ull * 3600 * 1000)
    {
        BYTE *player = NULL;
        float v[3];
        ULONGLONG now;
        int has;
        Sleep(200);
        AbilitiesWatch();
        BodyWatch();
        PlayWatch();
        /* where the player is, is for the editor: nobody reads it beside a player's copy */
        if (copy != 1)
            continue;
        ReadPtr(image + PLAYER_PTR_RVA, &player);
        has = player != NULL && ReadVec(player + POS_OFFSET, v);
        now = GetTickCount64();
        if (!has)
        {
            if (had != 0)
                Log("player none");
            had = 0;
            continue;
        }
        /* a line on a move of 1 cm or more (at most 5 a second); the same place again after 5 s (the editor sees it alive) */
        if (had != 1 || fabsf(v[0] - prev[0]) >= 1 || fabsf(v[1] - prev[1]) >= 1 || fabsf(v[2] - prev[2]) >= 1 || now - last > 5000)
        {
            Log("pos %.2f %.2f %.2f", v[0], v[1], v[2]);
            memcpy(prev, v, sizeof prev);
            last = now;
        }
        had = 1;
    }
    Log("stop");
    return 0;
}

BOOL WINAPI DllMain(HINSTANCE instance, DWORD reason, LPVOID reserved)
{
    (void)reserved;
    if (reason == DLL_PROCESS_ATTACH)
    {
        HANDLE t;
        DisableThreadLibraryCalls(instance);
        /* the kit's loading thread ends at once; nothing frees the module, it stays for the life of the game */
        t = CreateThread(NULL, 0, Worker, NULL, 0, NULL);
        if (t)
            CloseHandle(t);
    }
    return TRUE;
}
