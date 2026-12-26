/*
 * Water (0.9.72, the user's point 58): who wades in it and who drowns, what floats, what fire it puts out, how it sounds. How it looks: eck_water_draw.c.
 *
 * The kit says in eck_water.bin what water every level has (WaterMap.cs): cell by cell how high it stands and, 20 cm apart, how deep the ground lies under it, how far the shore is, how strong the
 * waves are. The game knows nothing of it: to it the sheets of water are furniture one goes through. All that happens in the water happens here, before each step of the world:
 *
 * Things. A body of the game is four points with a share of its mass each (water_report.md); where they were a step ago and two steps ago is how fast they go. The water lifts every ball the body is
 * made of by how deep it is under, each point by its share of that ball — so a barrel rights itself and a sword goes down — and holds back whatever moves in it. What floats is told by the name of its
 * model (Floats.tsv): wood, cloth and wicker do, metal, stone and glass do not. A sea rocks what floats and carries it to the shore.
 *
 * People. The deeper one stands in it, the slower he goes (the numbers of his gaits, as a power that quickens him changes them). Where the water is over his mouth he keeps his feet for a moment, then
 * he goes down and does not rise again there. He has breath for some seconds, then he loses strength and life — unless the waves or a friend bring him out. The dead, skeletons and golems need no air. Creatures keep out of deep water: it is no way to them on
 * the map the game leads them by, and a straight way ends at its edge; the player may go where he likes.
 *
 * Fires. A torch whose flame comes under water goes out (the game's own fire and its light) and can be lit again at another fire.
 */
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include "eck_keep.h"
#include "eck_net.h"
#include "eck_water.h"
#include "eck_water_draw.h"

#define TIME_NOW 0x4997D0
#define MIXER 0x4EEC90                      /* what the open air sounds by */
#define BODIES_MIXER 0x4EEBD0               /* steps, blows, what falls */
#define SOUND_ON 0x2B3D60
#define NODES_LOCK 0x49C1F0                 /* who goes along the objects of a level holds it */
#define NAVIGATION 0x4EE370
#define SECOND 83.333f                      /* steps of the world in a second */
#define FALL 0.1413f                        /* what weight adds to the way of a step, cm */
#define A_CHARACTER 0x31B4C8                /* tables: a character, his other parts and what he holds, a thing, a fire */
#define A_PART 0x31B688
#define A_THING 0x301C28
#define A_FIRE 0x30E9E8
#define DOWN 0x200                          /* the state of a character (+0xDF4): he lies; he is dead */
#define DEAD 0x800

static const Site Places[] = {
    {"Queue", 0x1A890, 24, "53 57 56 48 8D 64 24 E0 48 89 CB 48 89 D6 4C 89 C7 48 83 BB 08 08 00 00"},
    {"Lock", 0x1A410, 22, "48 8D 64 24 D8 48 89 C8 48 8D 48 08 E8 4F 6F FE FF 90 48 8D 64 24"},
    {"Unlock", 0x1A430, 22, "48 8D 64 24 D8 48 89 C8 48 8D 48 08 E8 3F 6F FE FF 90 48 8D 64 24"},
    {"Grow", 0xEE10, 18, "48 8D 64 24 D8 FF 15 1D C7 29 00 90 48 8D 64 24 28 C3"},
    {"Sound", 0xCD390, 32, "55 48 89 E5 48 8D 64 24 90 48 89 5D B0 48 89 7D B8 48 89 75 C0 4C 89 65 C8 66 0F 7F 75 D0 66 44"},
    {"SoundSet", 0xCCB60, 24, "55 48 89 E5 48 8D 64 24 90 48 89 5D B8 48 89 4D F8 48 8D 05 28 72 1E 00"},
    {"SoundOne", 0xCC810, 24, "55 48 89 E5 48 8D 64 24 A0 48 89 4D F8 C7 45 F4 00 00 00 00 48 8D 45 D0"},
    {"Channel", 0xCD520, 24, "48 8D 05 D9 68 1E 00 44 8B 41 08 8B 51 40 83 EA 01 44 39 C2 0F 8C 6E 00"},
    {"ChannelEnds", 0xCD690, 24, "55 48 89 E5 48 8D 64 24 C0 48 89 5D E8 48 89 4D F8 48 89 CA 48 8D 05 55"},
    {"Hurt", 0x159700, 32, "53 56 48 8D 64 24 D8 48 89 CB 40 30 F6 8B 05 15 28 1C 00 89 83 10 10 00 00 8B 83 F8 0D 00 00 25"},
    {"Wake", 0x8ADE0, 24, "53 57 56 41 54 48 8D 64 24 D8 48 89 CB 89 D6 80 BB 40 04 00 00 00 74 14"},
    {"Narrator", 0x1C2D60, 32, "53 48 8D 64 24 E0 48 89 CB 8B 05 C1 72 3A 00 83 E8 01 85 C0 0F 8C 66 00 00 00 B9 FF FF FF FF 90"},
    {"StraightWay", 0xC7AB0, 24, "53 57 56 41 54 41 55 41 56 41 57 48 8D A4 24 50 FF FF FF 66 0F 7F B4 24"},
};

/* ------------------------------------------------------------------ the file */

typedef struct { char name[16]; float heavy; } Floating;
enum { SAY_UNDER, SAY_CHOKES, SAY_DROWNED, SAYS };
/* somebody or something big falls in, a thing, a small thing; a foot in a puddle, up to the knee, deeper; breath under water, up out of it, choking; a wave that breaks at the shore */
enum { PLUNGE, SPLASH, DROP, STEP, WADE, SLOSH, BUBBLE, RISE, CHOKE, WAVE, KINDS };
static const struct { const char *name; float loud; } Kinds[KINDS] = {{"plunge", 0.66f}, {"splash", 0.46f}, {"drop", 0.28f}, {"step", 0.28f}, {"wade", 0.52f}, {"slosh", 0.54f}, {"bubble", 0.26f}, {"rise", 0.34f}, {"choke", 0.45f}, {"wave", 0.62f}};
/* what goes round and round: the surf, a pond, a brook, and what one hears with the head under water */
enum { SURF, LAKE, BROOK, UNDER, ROUNDS };
static const struct { const char *name; float loud, quick; } Rounds[ROUNDS] = {{"surf", 0.075f, 0.02f}, {"lake", 0.20f, 0.02f}, {"brook", 0.16f, 0.02f}, {"under", 0.40f, 0.08f}};

static WaterLook g_look;
static WaterLevel *g_levels;
static int g_level_count;
static const Floating *g_floats;            /* by their names */
static int g_float_count;
static const BYTE *g_sounds;                /* as they lie in the file */
static char *g_say[SAYS], *g_say_en[SAYS];
static volatile LONG g_level;               /* the level that has begun, by the thread of its steps; 0 — none */
static const WaterLevel *volatile g_here;   /* its water; NULL — it has none */
static CRITICAL_SECTION g_lock;

static const BYTE *SampleOf(const WaterLevel *level, int c, int r);

/* where still water stands beside other still water that is lower, and both are wet at the edge between them */
static void Falls(WaterLevel *level)
{
    int r, c, way, s, most = level->columns * level->rows * 2;
    if ((level->falls = (WaterFall *)HeapAlloc(GetProcessHeap(), 0, (SIZE_T)most * sizeof(WaterFall))) == NULL)
        return;
    for (r = 0; r < level->rows; r++)
        for (c = 0; c < level->columns; c++)
            for (way = 0; way < 2; way++)
            {
                const WaterCell *a = &level->cells[r * level->columns + c], *b;
                float x = 0, z = 0, drop;
                int count = 0;
                if ((way ? r + 1 >= level->rows : c + 1 >= level->columns) || !a->samples || a->sea)
                    continue;
                b = a + (way ? level->columns : 1);
                drop = fabsf(a->level - b->level);
                if (!b->samples || b->sea || drop < 2 || drop > 400)
                    continue;
                for (s = 0; s < WATER_SIDE; s++)
                {
                    int sc = way ? c * WATER_SIDE + s : (c + 1) * WATER_SIDE, sr = way ? (r + 1) * WATER_SIDE : r * WATER_SIDE + s;
                    const BYTE *one = SampleOf(level, way ? sc : sc - 1, way ? sr - 1 : sr), *two = SampleOf(level, sc, sr);
                    if (one && two && (*(const short *)one > 0 || *(const short *)two > 0))
                    {
                        x += level->x + sc * 20;
                        z += level->z + sr * 20;
                        count++;
                    }
                }
                if (count)
                {
                    WaterFall *f = &level->falls[level->fall_count++];
                    f->x = x / count;
                    f->z = z / count;
                    f->drop = drop;
                }
            }
}

static int Load(const wchar_t *dir)
{
    wchar_t path[MAX_PATH];
    HANDLE f;
    LARGE_INTEGER size;
    BYTE *all = NULL, *p, *end;
    DWORD got = 0, n;
    int i, k;
    _snwprintf_s(path, MAX_PATH, _TRUNCATE, L"%s\\eck_water.bin", dir);
    f = CreateFileW(path, GENERIC_READ, FILE_SHARE_READ, NULL, OPEN_EXISTING, 0, NULL);
    if (f == INVALID_HANDLE_VALUE)
        return 0;
    if (GetFileSizeEx(f, &size) && size.QuadPart >= 12 && size.QuadPart < 0x20000000 && (all = (BYTE *)HeapAlloc(GetProcessHeap(), 0, (SIZE_T)size.QuadPart)) != NULL &&
        (!ReadFile(f, all, (DWORD)size.QuadPart, &got, NULL) || got != (DWORD)size.QuadPart))
        got = 0;
    CloseHandle(f);
#define NEED(bytes) \
    if ((SIZE_T)(end - p) < (SIZE_T)(bytes)) \
        goto bad;
#define COUNT(most) \
    NEED(4) \
    n = U32AT(p, 0); \
    p += 4; \
    if (n > (most)) \
        goto bad;
    if (!all || !got || U32AT(all, 0) != 0x31545745)
        goto bad;
    p = all + 4;
    end = all + got;
    /* how it looks */
    COUNT(0x100000)
    NEED(n)
    if ((g_look.look = (char *)HeapAlloc(GetProcessHeap(), HEAP_ZERO_MEMORY, (SIZE_T)n + 1)) == NULL)
        goto bad;
    memcpy(g_look.look, p, n);
    p += n;
    COUNT(0x100000)
    NEED(n)
    if ((g_look.waves = (char *)HeapAlloc(GetProcessHeap(), HEAP_ZERO_MEMORY, (SIZE_T)n + 1)) == NULL)
        goto bad;
    memcpy(g_look.waves, p, n);
    p += n;
    COUNT(WATER_WAVES)
    if (n != WATER_WAVES)
        goto bad;
    NEED(WATER_WAVES * 3 * 16)
    g_look.table = (const float *)p;
    p += WATER_WAVES * 3 * 16;
    /* what is said, in two languages */
    COUNT(SAYS)
    for (i = 0, k = (int)n; i < k * 2; i++)
    {
        COUNT(1000)
        NEED(n)
        (i & 1 ? g_say_en : g_say)[i / 2] = GameString((const char *)p, (int)n);
        p += n;
    }
    /* what floats */
    COUNT(100000)
    NEED((SIZE_T)n * sizeof(Floating))
    g_floats = (const Floating *)p;
    g_float_count = (int)n;
    p += (SIZE_T)n * sizeof(Floating);
    /* the sounds: a name, the rate, how many samples, the channels and the bits of one (4 — packed, 16), how many bytes, they */
    g_sounds = p;
    COUNT(200)
    for (i = 0, k = (int)n; i < k; i++)
    {
        SIZE_T whole;
        NEED(32)
        n = U32AT(p, 28);
        whole = (SIZE_T)U32AT(p, 20) * (U32AT(p, 24) & 0xFF);
        if (U32AT(p, 20) > 0x1000000 || (U32AT(p, 24) & 0xFF) < 1 || (U32AT(p, 24) & 0xFF) > 2 || n != (U32AT(p, 24) >> 8 == 16 ? whole * 2 : (U32AT(p, 20) + 1) / 2 * (SIZE_T)(U32AT(p, 24) & 0xFF)))
            goto bad;
        p += 32;
        NEED(n)
        p += n;
    }
    /* the levels */
    COUNT(256)
    if ((g_levels = (WaterLevel *)HeapAlloc(GetProcessHeap(), HEAP_ZERO_MEMORY, (n + 1) * sizeof *g_levels)) == NULL)
        goto bad;
    for (i = 0, k = (int)n; i < k; i++)
    {
        WaterLevel *level = &g_levels[i];
        int cells, j;
        NEED(24)
        level->locale = U32AT(p, 0);
        level->columns = (int)U32AT(p, 4);
        level->rows = (int)U32AT(p, 8);
        level->x = F32AT(p, 12);
        level->z = F32AT(p, 16);
        cells = (int)U32AT(p, 20);
        p += 24;
        if (level->columns < 1 || level->rows < 1 || level->columns > 256 || level->rows > 256 ||
            (level->cells = (WaterCell *)HeapAlloc(GetProcessHeap(), HEAP_ZERO_MEMORY, (SIZE_T)level->columns * level->rows * sizeof(WaterCell))) == NULL)
            goto bad;
        for (j = 0; j < cells; j++)
        {
            int c, r, flat;
            WaterCell *cell;
            NEED(12)
            c = *(WORD *)p;
            r = *(WORD *)(p + 2);
            if (c >= level->columns || r >= level->rows)
                goto bad;
            cell = &level->cells[r * level->columns + c];
            cell->level = F32AT(p, 4);
            cell->sea = *(WORD *)(p + 8);
            cell->flat = flat = *(WORD *)(p + 10);
            p += 12;
            NEED(flat ? 6 : WATER_SIDE * WATER_SIDE * 6)
            cell->samples = p;
            p += flat ? 6 : WATER_SIDE * WATER_SIDE * 6;
            {
                int s, most = flat ? 1 : WATER_SIDE * WATER_SIDE, under = 0;
                for (s = 0; s < most; s++)
                    under += *(const short *)(cell->samples + s * 6) > 0;
                cell->wet = (float)under / most;
            }
        }
        Falls(level);
        level->open = level->columns > 4 && level->rows > 4;
        for (j = 0; j < level->columns * level->rows; j++)
            if ((j / level->columns == 0 || j / level->columns == level->rows - 1 || j % level->columns == 0 || j % level->columns == level->columns - 1) && !(level->cells[j].samples && level->cells[j].sea))
                level->open = 0;
    }
    g_level_count = k;
    return 1;
bad:
    Log("water off file=not-ours-or-newer");
    return 0;
#undef NEED
#undef COUNT
}

static const BYTE *SampleOf(const WaterLevel *level, int c, int r)
{
    const WaterCell *cell;
    if (c < 0 || r < 0 || c >= level->columns * WATER_SIDE || r >= level->rows * WATER_SIDE)
        return NULL;
    cell = &level->cells[r / WATER_SIDE * level->columns + c / WATER_SIDE];
    return !cell->samples ? NULL : cell->flat ? cell->samples : cell->samples + ((r % WATER_SIDE) * WATER_SIDE + c % WATER_SIDE) * 6;
}

void WaterSample(const WaterLevel *level, int c, int r, float out[4])
{
    /* a sample on the last edge of a cell is the first one of the next: where that has no water, the last but one of this */
    const BYTE *s = SampleOf(level, c, r);
    if (!s && c > 0)
        s = SampleOf(level, c - 1, r);
    if (!s && r > 0)
        s = SampleOf(level, c, r - 1);
    if (!s && c > 0 && r > 0)
        s = SampleOf(level, c - 1, r - 1);
    out[0] = s ? *(short *)s * 0.1f : -200;
    out[1] = s ? *(short *)(s + 2) : -3300.0f;
    out[2] = s ? s[4] / 255.0f : 0;
    out[3] = s ? s[5] : 250.0f;
}

/* the cell of water a place lies in; NULL — there is none */
static const WaterCell *CellAt(const WaterLevel *level, float x, float z)
{
    float c = (x - level->x) / 600, r = (z - level->z) / 600;
    const WaterCell *cell;
    if (!(c >= 0 && r >= 0 && c < level->columns && r < level->rows))
        return NULL;
    cell = &level->cells[(int)r * level->columns + (int)c];
    return cell->samples ? cell : NULL;
}

/* depth, shore, waves, things — between the samples */
static void Between(const WaterLevel *level, float x, float z, float out[4])
{
    float gx = (x - level->x) / 20, gz = (z - level->z) / 20, a[4], b[4], c[4], d[4], u, v;
    int column = (int)floorf(gx), row = (int)floorf(gz), i;
    WaterSample(level, column, row, a);
    WaterSample(level, column + 1, row, b);
    WaterSample(level, column, row + 1, c);
    WaterSample(level, column + 1, row + 1, d);
    u = gx - column;
    v = gz - row;
    for (i = 0; i < 4; i++)
        out[i] = (a[i] * (1 - u) + b[i] * u) * (1 - v) + (c[i] * (1 - u) + d[i] * u) * v;
}

static float SheetOf(const WaterCell *cell);

int WaterSheet(float x, float z, float *sheet, float *bottom)
{
    const WaterLevel *level = g_here;
    const WaterCell *cell = level ? CellAt(level, x, z) : NULL;
    float at[4];
    if (!cell)
        return 0;
    Between(level, x, z, at);
    *sheet = SheetOf(cell);
    /* (the map tells of no depth over four metres: WaterMap.Deepest) */
    *bottom = at[0] > 399 ? -1e9f : cell->level - at[0];
    return cell->sea ? 2 : 1;
}

/* ------------------------------------------------------------------ sounds */

#define TABLE 0x4EED40                      /* the sounds that have been read: 32 bytes each — its number for OpenAL, how many use it, how long it is, marks, its name */
#define TABLE_COUNT 0x2B3D80
#define TABLE_LOCK 0x4EED60
#define AL_GEN 0x4EE6A0
#define AL_DATA 0x4EE6D0

/* a set as the game's own: how many, the numbers in the table, the last two played, how many use it */
typedef struct { int count, sounds[16], last, before, users, entry; } SoundSet;
static SoundSet g_sets[KINDS];
static int g_round_sounds[ROUNDS];
static void *volatile g_sizzle;

/* four bits a sample (IMA): a channel after another in the file, one beside another for OpenAL */
static void Unpack(const BYTE *from, short *to, int frames, int channels)
{
    static const short Steps[89] = {
        7, 8, 9, 10, 11, 12, 13, 14, 16, 17, 19, 21, 23, 25, 28, 31, 34, 37, 41, 45, 50, 55, 60, 66, 73, 80, 88, 97, 107, 118, 130, 143, 157, 173, 190, 209, 230, 253, 279, 307, 337, 371, 408, 449, 494, 544, 598, 658,
        724, 796, 876, 963, 1060, 1166, 1282, 1411, 1552, 1707, 1878, 2066, 2272, 2499, 2749, 3024, 3327, 3660, 4026, 4428, 4871, 5358, 5894, 6484, 7132, 7845, 8630, 9493, 10442, 11487, 12635, 13899, 15289, 16818,
        18500, 20350, 22385, 24623, 27086, 29794, 32767};
    static const signed char Moves[8] = {-1, -1, -1, -1, 2, 4, 6, 8};
    int c, i;
    for (c = 0; c < channels; c++, from += (frames + 1) / 2)
    {
        int at = 0, index = 0;
        for (i = 0; i < frames; i++)
        {
            int code = from[i >> 1] >> (i & 1) * 4 & 15, step = Steps[index], d = step >> 3;
            d += (code & 4 ? step : 0) + (code & 2 ? step >> 1 : 0) + (code & 1 ? step >> 2 : 0);
            at = max(-32768, min(32767, code & 8 ? at - d : at + d));
            index = max(0, min(88, index + Moves[code & 7]));
            to[i * channels + c] = (short)at;
        }
    }
}

/* a sound of the kit's among those the game has read (as FUN_1000cc520 puts one there) */
static int SoundInto(const char *name, const void *samples, int count, int channels, int rate)
{
    BYTE *lock = PTRAT(GAME(TABLE_LOCK), 0), *entry;
    int at = 0, n, i;
    if (!lock || !PTRAT(GAME(AL_GEN), 0) || !PTRAT(GAME(AL_DATA), 0))
        return 0;
    ((void (*)(BYTE *))GAME(0x1A410))(lock);
    n = *(int *)GAME(TABLE_COUNT);
    for (i = 1; i < n && !at; i++)
        if (*(int *)(PTRAT(GAME(TABLE), 0) + i * 32) < 0)
            at = i;
    if (!at)
    {
        *(int *)GAME(TABLE_COUNT) = n + 1;
        ((void (*)(void *, __int64))GAME(0xEE10))(GAME(TABLE), (__int64)(n + 1) << 5);
        at = n;
    }
    entry = PTRAT(GAME(TABLE), 0) + at * 32;
    memset(entry, 0, 32);
    U32AT(entry, 4) = 1;
    memcpy(entry + 16, name, min(strlen(name), 15));
    ((void (*)(int, DWORD *))PTRAT(GAME(AL_GEN), 0))(1, (DWORD *)entry);
    ((void (*)(DWORD, DWORD, const void *, int, int))PTRAT(GAME(AL_DATA), 0))(U32AT(entry, 0), channels == 2 ? 0x1103 : 0x1101, samples, count * channels * 2, rate);
    U32AT(entry, 8) = (DWORD)((__int64)count * 1000 / rate);
    ((void (*)(BYTE *))GAME(0x1A430))(lock);
    return at;
}

/* once, when the first level with water has begun: in the main thread, as the game reads its own */
static void Sounds(void)
{
    static int done;
    const BYTE *p = g_sounds;
    int i, k, n;
    if (done || !PTRAT(GAME(MIXER), 0) || !PTRAT(GAME(BODIES_MIXER), 0) || !*GAME(SOUND_ON))
        return;
    done = 1;
    n = (int)U32AT(p, 0);
    p += 4;
    for (i = 0; i < n; i++)
    {
        char name[20] = "eck_";
        int count = (int)U32AT(p, 20), channels = (int)(U32AT(p, 24) & 0xFF), at = 0;
        short *whole = NULL;
        memcpy(name + 4, p, 12);
        if (U32AT(p, 24) >> 8 == 16)
            at = SoundInto(name, p + 32, count, channels, (int)U32AT(p, 16));
        else if ((whole = (short *)HeapAlloc(GetProcessHeap(), 0, (SIZE_T)count * channels * 2)) != NULL)
        {
            Unpack(p + 32, whole, count, channels);
            at = SoundInto(name, whole, count, channels, (int)U32AT(p, 16));
            HeapFree(GetProcessHeap(), 0, whole);
        }
        for (k = 0; k < KINDS && at > 0; k++)
            if (!strncmp((const char *)p, Kinds[k].name, strlen(Kinds[k].name)) && g_sets[k].count < 15)
                g_sets[k].sounds[g_sets[k].count++] = at;
        for (k = 0; k < ROUNDS && at > 0; k++)
            if (!strcmp((const char *)p, Rounds[k].name))
                g_round_sounds[k] = at;
        p += 32 + (SIZE_T)U32AT(p, 28);
    }
    for (k = 0; k < KINDS; k++)
    {
        g_sets[k].last = g_sets[k].before = -1;
        g_sets[k].users = 1;
    }
    g_sizzle = ((void *(*)(const char *))GAME(0xCCB60))(GameString("FireSizzleA", 11));
    Log("water sounds plunge=%d splash=%d drop=%d step=%d wade=%d slosh=%d bubble=%d rise=%d choke=%d wave=%d round=%d%d%d%d", g_sets[PLUNGE].count, g_sets[SPLASH].count, g_sets[DROP].count, g_sets[STEP].count,
        g_sets[WADE].count, g_sets[SLOSH].count, g_sets[BUBBLE].count, g_sets[RISE].count, g_sets[CHOKE].count, g_sets[WAVE].count, g_round_sounds[SURF] > 0, g_round_sounds[LAKE] > 0, g_round_sounds[BROOK] > 0, g_round_sounds[UNDER] > 0);
}

static float Dice(void) { return rand() / (float)RAND_MAX; }

static int g_played;                /* so many sounds of the water up to now */

/* the thread of the world's steps, as the game sounds steps and blows itself */
static void Play(void *set, const float at[3], float loud, float pitch)
{
    BYTE *mixer = PTRAT(GAME(BODIES_MIXER), 0);
    g_played++;
    if (mixer && set && *(int *)set > 0 && loud > 0.002f)
        ((void (*)(void *, void *, const float *, float, float, DWORD))GAME(0xCD390))(mixer, set, at, loud, pitch, 0);
}

static void Own(int kind, const float at[3], float loud, float pitch) { Play(&g_sets[kind], at, loud * Kinds[kind].loud, pitch * (0.94f + 0.12f * Dice())); }

/* ------------------------------------------------------------------ bodies in the water: the thread of the world's steps, before a step */

#define MOST_WET 512
#define BALLS 48

typedef struct
{
    BYTE *body;
    DWORD seen;                     /* the step it was in the water last */
    float share[4];                 /* of its mass, what each of its four points has */
    float weight[BALLS][4];         /* where its balls are, in shares of the points */
    float radius[BALLS], part[BALLS];
    int balls;
    float heavy;                    /* against water */
    float at[3], wide, push, foam;
    float down;                     /* how fast it went down lately, cm/s (a foot that is being put down) */
    DWORD sounded;
} Wet;

static Wet g_wet[MOST_WET];
static DWORD g_steps;
static float g_seconds;             /* the clock of the world, for the waves */
static float g_near[2];             /* where the player is */

/* what goes to the thread that draws */
typedef struct { BYTE *body; float x, z, wide, push, foam; } Shown;
static Shown g_shown[MOST_WET];
static int g_shown_count;

static Wet *WetOf(BYTE *body)
{
    unsigned h = (unsigned)(((ULONG_PTR)body >> 5) * 2654435761u) % MOST_WET, i;
    Wet *spare = NULL;
    for (i = 0; i < 32; i++)
    {
        Wet *w = &g_wet[(h + i) % MOST_WET];
        if (w->body == body)
            return w;
        if (!spare && (!w->body || g_steps - w->seen > 200))
            spare = w;
    }
    if (!spare)
        return NULL;
    memset(spare, 0, sizeof *spare);
    spare->body = body;
    spare->seen = g_steps - 1000;
    return spare;
}

/* how heavy a thing is against water, by the name of its model; what is not told of sinks */
static float Heavy(const BYTE *body)
{
    const BYTE *node = PTRAT(body, 0x18);
    char name[17];
    int lo = 0, hi = g_float_count - 1, i;
    if (!node)
        return 5;
    memcpy(name, node + 0x140, 16);
    name[16] = 0;
    for (i = 0; i < 16; i++)
        if (name[i] >= 'A' && name[i] <= 'Z')
            name[i] += 32;
    for (i = (int)strlen(name); i < 16; i++)
        name[i] = 0;
    while (lo <= hi)
    {
        int mid = (lo + hi) / 2, c = memcmp(name, g_floats[mid].name, 16);
        if (!c)
            return max(0.06f, g_floats[mid].heavy);
        if (c < 0)
            hi = mid - 1;
        else
            lo = mid + 1;
    }
    return 5;
}

/* how a body is made: the shares of its points, and some of its balls by them */
static int Learn(Wet *w, const BYTE *body, float heavy)
{
    /* (its points and its balls as they lie in the body's own space) */
    const float *points = (const float *)(body + 0x58), *factor = (const float *)(body + 0xA0), *ball = (const float *)PTRAT(body, 0x310);
    int n = (int)U32AT(body, 0x30C), i, k;
    float e[3][3], c[3][3], det, sum = 0, room = 0, off[4], middle[3] = {0, 0, 0}, from[BALLS][3], own[BALLS];
    int turn;
    if (!ball || n < 1 || n > 20000)
        return 0;
    for (i = 0; i < 4; i++)
        sum += w->share[i] = factor[i] > 1e-6f ? 4 / factor[i] : 0;
    if (!(sum > 0))
        return 0;
    for (i = 0; i < 4; i++)
        w->share[i] = max(0.02f, w->share[i] / sum);
    for (i = 0; i < 3; i++)
        for (k = 0; k < 3; k++)
            e[i][k] = points[(i + 1) * 3 + k] - points[k];
#define CROSS(o, a, b) (o[0] = a[1] * b[2] - a[2] * b[1], o[1] = a[2] * b[0] - a[0] * b[2], o[2] = a[0] * b[1] - a[1] * b[0])
    CROSS(c[0], e[1], e[2]);
    CROSS(c[1], e[2], e[0]);
    CROSS(c[2], e[0], e[1]);
    det = e[0][0] * c[0][0] + e[0][1] * c[0][1] + e[0][2] * c[0][2];
    if (!(fabsf(det) > 1e-3f))
        return 0;
    for (i = 0; i < 4; i++)
        for (k = 0; k < 3; k++)
            middle[k] += w->share[i] * (points[i * 3 + k] - points[k]);
    w->balls = min(n, BALLS);
    for (i = 0; i < w->balls; i++)
    {
        const float *b = ball + (__int64)i * n / w->balls * 4;
        float at[3], left = 1;
        for (k = 0; k < 3; k++)
            at[k] = b[k] - points[k];
        for (k = 0; k < 3; k++)
        {
            w->weight[i][k + 1] = (at[0] * c[k][0] + at[1] * c[k][1] + at[2] * c[k][2]) / det;
            left -= w->weight[i][k + 1];
        }
        w->weight[i][0] = left;
        w->radius[i] = max(1, b[3]);
        room += own[i] = w->part[i] = b[3] * b[3] * b[3];
        for (k = 0; k < 3; k++)
            from[i][k] = at[k] - middle[k];
    }
    if (!(room > 0))
        return 0;
    /* The balls tell where the shape is, not how heavy it is there: as if it were of one matter each gets so much of the whole that their middle is that of its weight. (Else the thick end of a torch is
       a float and it stands in the water like a candle) */
    for (turn = 0; turn < 6; turn++)
    {
        float m[3] = {0, 0, 0}, q[3][3] = {{0}}, inv[3][3], d, trace, tilt[3];
        int j;
        for (i = 0; i < w->balls; i++)
            for (k = 0; k < 3; k++)
            {
                m[k] += w->part[i] * from[i][k];
                for (j = 0; j < 3; j++)
                    q[k][j] += w->part[i] * from[i][k] * from[i][j];
            }
        trace = q[0][0] + q[1][1] + q[2][2];
        if (!(trace > 0))
            break;
        for (k = 0; k < 3; k++)
            q[k][k] += trace * 0.002f;
        CROSS(inv[0], q[1], q[2]);
        CROSS(inv[1], q[2], q[0]);
        CROSS(inv[2], q[0], q[1]);
        d = q[0][0] * inv[0][0] + q[0][1] * inv[0][1] + q[0][2] * inv[0][2];
        if (!(fabsf(d) > 0))
            break;
        for (k = 0; k < 3; k++)
            tilt[k] = -(m[0] * inv[0][k] + m[1] * inv[1][k] + m[2] * inv[2][k]) / d;
        for (i = 0; i < w->balls; i++)
            w->part[i] = max(own[i] * 0.02f, w->part[i] * max(0.1f, 1 + tilt[0] * from[i][0] + tilt[1] * from[i][1] + tilt[2] * from[i][2]));
    }
    for (room = 0, i = 0; i < w->balls; i++)
        room += w->part[i];
    memcpy(off, w->share, sizeof off);
    for (i = 0; i < w->balls; i++)
    {
        w->part[i] /= room;
        for (k = 0; k < 4; k++)
            off[k] -= w->part[i] * w->weight[i][k];
    }
    for (i = 0; i < w->balls; i++)
        for (k = 0; k < 4; k++)
            w->weight[i][k] += off[k];
    w->heavy = heavy;
    return 1;
}
#undef CROSS

/* how much the waves lift the surface here and now (the picture has more of them: this is what a barrel feels). The sheet that is drawn stays where it is and what is under it looks as deep as the
   ground is there: so what floats is never lower than it */
static float Swell(float x, float z, float wild)
{
    float t = g_seconds;
    return 1.6f + wild * wild * (4.4f + 2.9f * sinf(t * 1.21f + x * 0.0105f + z * 0.0064f) + 1.8f * sinf(t * 1.87f - x * 0.0083f + z * 0.0142f)) + (1 - wild) * 0.25f * sinf(t * 1.4f + x * 0.03f + z * 0.02f);
}

/* how high the water stands at a place: the sheet of a sea lies over its calm water, for the waves to run up the shore on it (GroundWater.RunsUp) */
#define RUNS_UP 17
static float SheetOf(const WaterCell *cell) { return cell->level + (cell->sea ? RUNS_UP : 0); }

static float High(const WaterCell *cell, float x, float z, const float here[4])
{
    float u = max(0, min(1, here[0] / 40));
    return cell->level + Swell(x, z, here[2]) + (cell->sea ? RUNS_UP * u * u * (3 - 2 * u) : 0);
}

static const float Nowhere[3] = {0, 0, 0};

/* a body's place is told from that of its part of the level */
static const float *ShiftOf(const BYTE *body)
{
    const BYTE *node = PTRAT(body, 0x18), *above = node ? PTRAT(node, 0x130) : NULL;
    return above ? (const float *)(above + 0x64) : Nowhere;
}

/* 1 — the water carries it: who is on his feet carries himself */
static int Carried(const BYTE *body, float *heavy)
{
    const BYTE *table = PTRAT(body, 0), *who;
    if (table == GAME(A_THING))
    {
        *heavy = Heavy(body);
        return 1;
    }
    who = PTRAT(body, 0x580);
    /* a body goes down slowly; what is in a hand goes with the hand */
    *heavy = 1.07f;
    return who && (table == GAME(A_CHARACTER) || (int)U32AT(body, 0x468) >= 0) && (U32AT(who, 0xDF4) & (DOWN | DEAD)) && !NetLed(who);
}

static void Wake(BYTE *body, int steps)
{
    BYTE *root = PTRAT(body, 0x420);
    ((void (*)(BYTE *, int))GAME(0x8ADE0))(root ? root : body, steps);
}

static void Body(const WaterLevel *level, BYTE *body)
{
    const BYTE *table = PTRAT(body, 0);
    const float *shift, *ball = (const float *)(body + 0x280);
    float x, y, z, radius = ball[3], here[4], high, slope[2] = {0, 0}, heavy, speed[3] = {0, 0, 0}, quick, under = 0, lift[4] = {0, 0, 0, 0}, hold, size, fall, flat, over, wide;
    const WaterCell *cell;
    float *was = (float *)(body + 0x150), *is = (float *)(body + 0x120);
    Wet *w;
    int i, k, carried, fresh, part = table == GAME(A_PART) || table == GAME(A_CHARACTER), bone;
    if (table != GAME(A_THING) && !part)
        return;
    shift = ShiftOf(body);
    x = ball[0] + shift[0];
    y = ball[1] + shift[1];
    z = ball[2] + shift[2];
    if ((cell = CellAt(level, x, z)) == NULL || y - radius > cell->level + 30)
        return;
    Between(level, x, z, here);
    high = High(cell, x, z, here);
    /* (what lies in a cellar under the sea is not in the sea: the ground is over it) */
    if (here[0] < 1 || y - radius > high || y < cell->level - here[0] - 60)
        return;
    bone = part ? (int)U32AT(body, 0x468) : -2;
    carried = Carried(body, &heavy);
    if ((w = WetOf(body)) == NULL)
        return;
    fresh = g_steps - w->seen > 30;
    if ((!w->balls || w->heavy != heavy) && !Learn(w, body, heavy))
        return;
    for (i = 0; i < 4; i++)
        for (k = 0; k < 3; k++)
            speed[k] += (is[i * 3 + k] - was[i * 3 + k]) * 0.25f;
    quick = sqrtf(speed[0] * speed[0] + speed[1] * speed[1] + speed[2] * speed[2]);
    if (!(quick < 200))
        return;
    if (radius > 25 && here[2] > 0.05f)
    {
        /* the slope of the wave under a big one */
        slope[0] = (Swell(x + 30, z, here[2]) - Swell(x - 30, z, here[2])) / 60;
        slope[1] = (Swell(x, z + 30, here[2]) - Swell(x, z - 30, here[2])) / 60;
    }
    for (i = 0; i < w->balls; i++)
    {
        const float *by = w->weight[i];
        float r = w->radius[i], at[3], in;
        for (k = 0; k < 3; k++)
            at[k] = by[0] * is[k] + by[1] * is[3 + k] + by[2] * is[6 + k] + by[3] * is[9 + k] + shift[k];
        in = (high + slope[0] * (at[0] - x) + slope[1] * (at[2] - z) - at[1] + r) / (2 * r);
        if (in <= 0)
            continue;
        in = min(1, in) * w->part[i];
        under += in;
        for (k = 0; k < 4; k++)
            lift[k] += in * by[k];
    }
    if (under <= 0.001f)
        return;
    if (carried)
    {
        float flow[3] = {0, 0, 0};
        int floats = w->heavy < 1;
        if ((floats || part) && here[2] > 0.02f && here[1] < 1800)
        {
            /* the sea takes it to the shore, there and back with every wave */
            float a[4], b[4], dx, dz, n, by;
            Between(level, x + 40, z, a);
            Between(level, x, z + 40, b);
            dx = here[1] - a[1];
            dz = here[1] - b[1];
            n = sqrtf(dx * dx + dz * dz);
            by = here[2] * (7 + 24 * sinf(g_seconds * 1.208f + here[1] * 0.0098f)) / SECOND;
            if (n > 1)
                flow[0] = dx / n * by, flow[2] = dz / n * by;
        }
        hold = min(0.35f, under * (0.020f + 0.045f * quick));
        for (i = 0; i < 4; i++)
        {
            float up = FALL / w->heavy * lift[i] / w->share[i];
            up = max(-6 * FALL, min(up, 6 * FALL));
            for (k = 0; k < 3; k++)
            {
                float v = is[i * 3 + k] - was[i * 3 + k];
                v += (flow[k] - v) * hold;
                if (k == 1)
                    v += up;
                was[i * 3 + k] = is[i * 3 + k] - v;
            }
        }
        /* on the waves nothing comes to rest (far off nobody sees it) */
        if (floats && here[2] > 0.05f && (g_steps + ((ULONG_PTR)body >> 5)) % 8 == 0 && fabsf(x - g_near[0]) < 3500 && fabsf(z - g_near[1]) < 3500)
            Wake(body, 100);
    }
    /* what it does to the water, and how it sounds */
    over = max(0, high - (y + radius * 0.6f));
    wide = min(radius, 48);
    size = min(1, radius / 40);
    fall = -speed[1] * SECOND;
    flat = sqrtf(speed[0] * speed[0] + speed[2] * speed[2]) * SECOND;
    w->at[0] = x;
    w->at[1] = high;
    w->at[2] = z;
    w->wide = max(8, wide * 0.8f);
    w->push = min(3.2f, wide * 0.085f) * min(1, under * 2.5f) * expf(-over / max(6, wide));
    w->foam = max(w->foam - 0.02f, max(0, min(1, (quick * SECOND - 130) / 330)) * expf(-over / 12) * (0.35f + 0.65f * size));
    if (fresh)
    {
        w->down = 0;
        if (fall > 90 && g_steps - w->sounded > 25 && (bone == 0 || bone == -2))
        {
            int big = part || radius > 26;
            w->sounded = g_steps;
            w->foam = 1;
            Own(big ? PLUNGE : radius > 11 ? SPLASH : DROP, w->at, min(1, (fall - 40) / 420) * (part ? 1 : 0.45f + 0.55f * size), big ? 0.92f : 1.15f - 0.25f * size);
            Log("water %s in at %.0f %.0f, %.0f cm/s", big ? "plunge" : radius > 11 ? "splash" : "drop", x, z, fall);
        }
    }
    if ((bone == 3 || bone == 6) && !carried)
    {
        /* a foot is put down in it */
        float in = high - (y - radius * 0.5f);
        if (w->down > 28 && fall < 9 && in > 1.5f && g_steps - w->sounded > 20)
        {
            float loud = min(1, 0.35f + in / 45) * min(1, 0.45f + w->down / 260);
            w->sounded = g_steps;
            Own(in < 7 ? STEP : in < 48 ? WADE : SLOSH, w->at, in < 7 ? min(1, 0.5f + w->down / 300) : loud, 1);
            w->foam = max(w->foam, 0.35f + 0.3f * loud);
        }
        w->down = max(fall, w->down * 0.86f);
    }
    else if (bone == -2 && flat > 60 && g_steps - w->sounded > 90 && under < 0.9f && radius > 18)
    {
        /* a thing that is drawn through it */
        w->sounded = g_steps;
        Own(SLOSH, w->at, min(1, flat / 300) * size, 0.95f);
    }
    w->seen = g_steps;
}

static volatile DWORD g_head_under;     /* the step the player's head was under water last */

/* ------------------------------------------------------------------ the waves that come in */

/* The same numbers as in Water.glsl (wtrHash, wtrNoise, wtrTrain, wtrMood): the thread of the steps knows by them when a wave one sees comes to a place of the shore, which one it is and how strong */
static float WaveDice(float x, float y)
{
    DWORD n = ((DWORD)(int)x * 1597334673u ^ (DWORD)(int)y * 3812015801u) * 1597334673u;
    n ^= n >> 15;
    n *= 2246822519u;
    n ^= n >> 13;
    return (n & 0xFFFFFF) / 16777215.0f;
}

static float Noise(float x, float y)
{
    float px = floorf(x), py = floorf(y), u = x - px, v = y - py;
    u = u * u * (3 - 2 * u);
    v = v * v * (3 - 2 * v);
    return (WaveDice(px, py) * (1 - u) + WaveDice(px + 1, py) * u) * (1 - v) + (WaveDice(px, py + 1) * (1 - u) + WaveDice(px + 1, py + 1) * u) * v;
}

#define WAVE_LONG 640.0f        /* WTR_LONG, WTR_PERIOD */
#define WAVE_PERIOD 5.2f
static float Train(float x, float z, float shore, float t)
{
    return shore / WAVE_LONG + t / WAVE_PERIOD + Noise(x * 0.0010f + 7.3f, z * 0.0010f + 7.3f) * 0.62f + Noise(x * 0.0043f + 3.1f, z * 0.0043f + 3.1f) * 0.10f + Noise(x * 0.0131f + 1.7f, z * 0.0131f + 1.7f) * 0.034f +
        Noise(x * 0.038f + t * 0.23f, z * 0.038f + t * 0.23f) * 0.010f;
}

static float Mood(float n, float x, float z) { return 0.42f + 0.35f * WaveDice(n, 5) + 0.62f * Noise(x * 0.0024f + n * 17, z * 0.0024f + n * 17); }

/* from a place to the edge of the sea nearest to it, by how the way to the shore falls; along — which way the edge goes there. 0 — there is none near, or no waves come to it */
static int Edge(const WaterLevel *level, float at[2], float along[2], float *strong)
{
    float here[4], a[4], b[4], gx, gz, g;
    int i;
    for (i = 0; i < 5; i++)
    {
        Between(level, at[0], at[1], here);
        if (fabsf(here[1]) > 3100)
            return 0;
        Between(level, at[0] + 40, at[1], a);
        Between(level, at[0] - 40, at[1], b);
        gx = a[1] - b[1];
        Between(level, at[0], at[1] + 40, a);
        Between(level, at[0], at[1] - 40, b);
        gz = a[1] - b[1];
        g = sqrtf(gx * gx + gz * gz);
        if (!(g > 16) || g > 400)
            return 0;
        along[0] = -gz / g;
        along[1] = gx / g;
        *strong = here[2];
        if (fabsf(here[1]) < 25)
            return here[2] > 0.12f;
        at[0] -= gx / g * here[1];
        at[1] -= gz / g * here[1];
    }
    return 0;
}

/* Each wave is heard where it breaks and when it does: at the shore nearest to him and at two places beside it. A recording of one wave is loudest 1.2 s after it begins (WaterSounds.bin, «wave»), a wave when it
   has come to the edge of the beach, so it begins so much sooner */
#define WAVE_LEAD 1.35f
static void Breaking(const WaterLevel *level, const BYTE *player)
{
    static struct { float number; DWORD step; } last[3];
    float t = (U32AT(GAME(TIME_NOW), 0) % 3600000) / 1000.0f, first[2], along[2], other[2], at[3], strong;
    int i;
    if (g_steps % 8)
        return;
    first[0] = F32AT(player, 0xB34);
    first[1] = F32AT(player, 0xB3C);
    if (!Edge(level, first, along, &strong))
        return;
    for (i = 0; i < 3; i++)
    {
        const WaterCell *cell;
        float place[2], n, force;
        /* (the two others 11 m along the shore to either side) */
        place[0] = first[0] + along[0] * 1100 * (i == 1 ? 1 : i == 2 ? -1 : 0);
        place[1] = first[1] + along[1] * 1100 * (i == 1 ? 1 : i == 2 ? -1 : 0);
        if (i && !Edge(level, place, other, &strong))
            continue;
        n = floorf(Train(place[0], place[1], 0, t + WAVE_LEAD));
        if (n == last[i].number)
            continue;
        last[i].number = n;
        /* (he has gone along the shore: that is no new wave) */
        if (g_steps - last[i].step < (DWORD)(SECOND * 2.8f) && g_steps >= last[i].step)
            continue;
        last[i].step = g_steps;
        if ((cell = CellAt(level, place[0], place[1])) == NULL)
            continue;
        at[0] = place[0];
        at[1] = cell->level + 20;
        at[2] = place[1];
        force = max(0.25f, min(1, (Mood(n, place[0], place[1]) - 0.25f) / 0.95f)) * strong / (0.35f + strong) * 1.35f;
        if (g_head_under && g_steps - g_head_under < 8)
            force *= 0.2f;
        Own(WAVE, at, force * (i ? 0.7f : 1), 0.94f + 0.12f * Dice());
    }
}

/* ------------------------------------------------------------------ people */

#define MOST_PEOPLE 128
#define NUMBERS 0x1A0           /* the numbers of a race: +0x18 its four gaits, 20 bytes each, the speed first (eck_abilities.c, StartBoost) */

typedef struct
{
    BYTE *who, *old;            /* the numbers he had; NULL — he has them */
    BYTE *head;
    DWORD seen;
    float copy[NUMBERS / 4], slow, air, tall, feet;
    int told, was_in, even, seen_tall, was_under, under;    /* so many steps his mouth is under water */
    DWORD bubbled;
} Wader;

static Wader g_waders[MOST_PEOPLE];
static volatile LONG g_word;    /* SAY_… + 1: for the thread that draws */

static void HandsOff(Wader *w)
{
    if (w->old && PTRAT(w->who, 0x12C0) == (BYTE *)w->copy + 0x18)
        PTRAT(w->who, 0x12C0) = w->old;
    w->old = NULL;
}

/* somebody else is about to change the numbers of his gaits: those of before the water come back first; before the next step the water has its say again */
void WaterHandsOff(BYTE *who)
{
    int i;
    for (i = 0; i < MOST_PEOPLE; i++)
        if (g_waders[i].who == who)
            HandsOff(&g_waders[i]);
}

static Wader *WaderOf(BYTE *who, int make)
{
    int i;
    Wader *spare = NULL;
    for (i = 0; i < MOST_PEOPLE; i++)
        if (g_waders[i].who == who)
            return &g_waders[i];
        else if (!spare && !g_waders[i].who)
            spare = &g_waders[i];
    if (!make || !spare)
        return NULL;
    memset(spare, 0, sizeof *spare);
    spare->who = who;
    spare->slow = spare->air = 1;
    spare->tall = 152;
    return spare;
}

/* people (those who rot do not), ogres, ghouls, gobblers; not skeletons, golems, wraiths and what has been made */
static int Breathes(const BYTE *who)
{
    const BYTE *record = PTRAT(who, 0x10A0);
    int race = record ? (int)((U32AT(record, 0x54) >> 8) & 0xFF) + 1 : 1;
    return race == 1 ? !record || F32AT(record, 0x90) < 0.3f : race >= 4 && race <= 9;
}

/* so many times slower by how deep he stands in it */
static void Slowed(Wader *w, float deep, float size)
{
    float want = deep < 1 ? 1 : max(0.27f, 0.88f - 0.56f * powf(min(1.4f, deep / (95 * size)), 0.65f)), *copy = w->copy;
    const float *old;
    int g;
    if (deep < 4 && deep >= 1)
        want = 1 + (want - 1) * (deep - 1) / 3;
    /* (a jerk of the speed makes him fall) */
    w->slow += max(-0.015f, min(0.015f, want - w->slow));
    if (w->old && PTRAT(w->who, 0x12C0) != (BYTE *)copy + 0x18)
        w->old = NULL;          /* somebody has given him others meanwhile */
    if (w->slow > 0.995f)
    {
        HandsOff(w);
        return;
    }
    if (!w->old)
    {
        BYTE *is = PTRAT(w->who, 0x12C0);
        if (!is)
            return;
        memcpy(copy, is - 0x18, NUMBERS);
        w->old = is;
        PTRAT(w->who, 0x12C0) = (BYTE *)copy + 0x18;
    }
    old = (const float *)(w->old - 0x18);
    for (g = 0; g < 4; g++)
        copy[6 + g * 5] = old[6 + g * 5] * w->slow;
}

/* the middle of his head */
static int HeadOf(Wader *w, float at[3])
{
    BYTE *who = w->who, **parts = (BYTE **)PTRAT(who, 0x918);
    int n = (int)U32AT(who, 0x910), i;
    const float *shift, *ball;
    if (!w->head || PTRAT(w->head, 0x580) != who || U32AT(w->head, 0x468) != 9)
    {
        w->head = NULL;
        for (i = 0; parts && i < n && i < 64; i++)
            if (parts[i] && U32AT(parts[i], 0x468) == 9)
                w->head = parts[i];
        if (!w->head)
            return 0;
    }
    shift = ShiftOf(w->head);
    ball = (const float *)(w->head + 0x280);
    for (i = 0; i < 3; i++)
        at[i] = ball[i] + shift[i];
    return 1;
}

static void Person(const WaterLevel *level, BYTE *who, int mine)
{
    float x = F32AT(who, 0xADC), feet = F32AT(who, 0xAE0), z = F32AT(who, 0xAE4), head[3], size, here[4], deep = 0, most = F32AT(who, 0x103C), mouth;
    const WaterCell *cell = CellAt(level, x, z);
    DWORD state = U32AT(who, 0xDF4);
    Wader *w = WaderOf(who, 0);
    int down = (state & DOWN) != 0, under = 0;
    if (cell)
    {
        Between(level, x, z, here);
        if (here[0] > 0 && feet > cell->level - here[0] - 80)
            deep = High(cell, x, z, here) - 1.6f - feet;
    }
    if (deep < 1 && !w)
        return;
    if (!w && (w = WaderOf(who, 1)) == NULL)
        return;
    w->seen = g_steps;
    if (state & DEAD)
    {
        HandsOff(w);
        return;
    }
    if (!HeadOf(w, head))
        return;
    /* how high his head is when he stands: as a man's till it is seen — on even ground, for down a bank the feet go before it */
    w->even = fabsf(feet - w->feet) < 0.5f ? w->even + 1 : 0;
    w->feet = feet;
    if (!down && w->even > 25 && (!w->seen_tall || head[1] - feet > w->tall))
    {
        w->tall = max(60, min(420, head[1] - feet));
        w->seen_tall = 1;
    }
    size = w->tall / 152;
    Slowed(w, down ? 0 : deep, size);
    if (mine && deep >= 1 && (!w->was_in || g_steps % 200 == 0))
        Log("water he %s in %.0f cm, %.2f of his speed, breath %.2f, health %.3f vigour %.3f of %.3f, sounds %d", down ? "lies" : "stands", deep, w->slow, w->air, F32AT(who, 0xD5C), F32AT(who, 0xD58), most, g_played);
    w->was_in = deep >= 1;
    mouth = head[1] - 5 * size;
    if (Breathes(who) && (cell = CellAt(level, head[0], head[2])) != NULL)
    {
        Between(level, head[0], head[2], here);
        under = here[0] > 0 && mouth < High(cell, head[0], head[2], here) - 3 && mouth > cell->level - here[0] - 80;
    }
    if (under && mine)
        g_head_under = g_steps;
    if (!under && w->was_under && w->under > 0.4f * SECOND)
        Own(RISE, head, 0.45f + 0.55f * (1 - w->air), size > 1.3f ? 0.85f : 1);
    w->was_under = under;
    if (!under)
    {
        w->air = min(1, w->air + 1 / (3 * SECOND));
        w->under = max(0, w->under - 2);
        if (w->air >= 1)
        {
            w->told = 0;
            if (deep < 1 && !w->old)
                w->who = NULL;
        }
        return;
    }
    /* where he cannot stand with his mouth over it he keeps his feet for a moment only; the balance the game finds at nought is lost (+0x12B0), and without it nobody rises */
    if (w->under < 100000)
        w->under++;
    if (High(cell, head[0], head[2], here) - cell->level + here[0] > w->tall - 8 * size && (down || w->under > 2.2f * SECOND))
    {
        if (!down && w->under < 2.2f * SECOND + 2)
            Log("water takes the feet of %s at %.0f %.0f %.0f", mine ? "the player" : "one", x, feet, z);
        F32AT(who, 0x12B0) = 0;
    }
    w->air -= (down ? 1 / 7.0f : 1 / 13.0f) / SECOND;
    if (g_steps - w->bubbled > (w->air > 0.4f ? 85u : 45u) + rand() % 40)
    {
        float at[3];
        at[0] = head[0];
        at[1] = cell->level;
        at[2] = head[2];
        w->bubbled = g_steps;
        Own(BUBBLE, at, 0.8f, 1);
    }
    if (mine && w->told < 1 && w->air < 0.93f)
    {
        w->told = 1;
        InterlockedExchange(&g_word, SAY_UNDER + 1);
        Log("water over his mouth at %.0f %.0f, %.0f deep, he is %.0f tall", head[0], head[2], here[0], w->tall);
    }
    if (w->air > 0)
        return;
    w->air = 0;
    if (w->told < 2)
    {
        w->told = 2;
        Own(CHOKE, head, 1, size > 1.3f ? 0.8f : 1);
        if (mine)
            InterlockedExchange(&g_word, SAY_CHOKES + 1);
        Log("water one is choking at %.0f %.0f%s", head[0], head[2], mine ? ", the player" : "");
    }
    F32AT(who, 0xD5C) -= most * 0.125f / SECOND;
    F32AT(who, 0xD58) = max(0, min(F32AT(who, 0xD58) - most * 0.30f / SECOND, F32AT(who, 0xD5C)));
    if (F32AT(who, 0xD5C) < most * 0.02f && w->told < 3)
    {
        /* the game's own way to die */
        w->told = 3;
        ((char (*)(BYTE *, float, float, char))GAME(0x159700))(who, most, most, 1);
        Log("water has drowned one at %.0f %.0f%s", head[0], head[2], mine ? ", the player" : "");
        if (mine)
            InterlockedExchange(&g_word, SAY_DROWNED + 1);
    }
}

/* ------------------------------------------------------------------ fires */

#define MOST_FIRES 256
typedef struct { BYTE *node, *fire; DWORD number; float bright, at[3]; int out; DWORD born, since, wet; } Fire;
static Fire g_fires[MOST_FIRES];
static int g_fire_count;
static DWORD g_wet_torches[64];     /* the numbers of things whose fire the water has put out: such a one stays out in a bag, too, and in another level */
#define IN_HAND 0xFFFF0000u         /* + 0, 1: what the player holds has no number of its own, only its hand */
static struct { float at[3]; DWORD since; } g_gone[8];     /* fires that were out and are there no more: taken into a hand or let fall, it is another object the next moment */
static DWORD g_look_at;             /* the step of the next look */

static int AnyOut(void)
{
    int i;
    for (i = 0; i < 64; i++)
        if (g_wet_torches[i])
            return 1;
    return 0;
}

static int Out(DWORD number, int set)
{
    int i, spare = -1;
    /* (only the save's own numbers are of one thing; those of the base are of all torches) */
    if (!(number & 0xC0000000))
        return 0;
    for (i = 0; i < 64; i++)
        if (g_wet_torches[i] == number)
        {
            if (set == 0)
                g_wet_torches[i] = 0;
            return 1;
        }
        else if (!g_wet_torches[i])
            spare = i;
    if (set > 0 && spare >= 0)
        g_wet_torches[spare] = number;
    return 0;
}

/* they go into the saves of the game: a torch the water has put out does not burn again when a save is opened, and one that burned then does */
static int WriteOut(DWORD *to)
{
    int i, n = 0;
    for (i = 0; i < 64; i++)
        if (g_wet_torches[i])
            to[n++] = g_wet_torches[i];
    return n;
}

static void ReadOut(const DWORD *from, int words)
{
    memset(g_wet_torches, 0, sizeof g_wet_torches);
    memcpy(g_wet_torches, from, max(0, min(words, 64)) * sizeof(DWORD));
}

static void NoneOut(void) { memset(g_wet_torches, 0, sizeof g_wet_torches); }

static const KeptPart KeptTorches = {"_eck_torches", 0x31545745, 64, WriteOut, ReadOut, NoneOut};

static int Near(const float a[3], const float b[3]) { return fabsf(a[0] - b[0]) + fabsf(a[1] - b[1]) + fabsf(a[2] - b[2]) < 260; }

static void Burn(Fire *f, int on)
{
    BYTE *light = PTRAT(f->fire, 0x168);
    f->out = !on;
    f->fire[0x22C] = (BYTE)on;
    if (light)
        F32AT(light, 0x2C8) = on ? f->bright : 0.0001f;
}

/* the fires below a node, and what lies under water at the beginning and should float: it wakes */
static void Look(const WaterLevel *level, BYTE *player, BYTE *node, DWORD number, int first, int depth)
{
    BYTE *has = PTRAT(node, 0x160), **list = (BYTE **)PTRAT(node, 0x120);
    int last = (int)U32AT(node, 0x118), i;
    if (U32AT(node, 0x180) && number < IN_HAND)
        number = U32AT(node, 0x180);
    if (has && PTRAT(has, 0) == GAME(A_PART) && PTRAT(has, 0x580) == player)
        for (i = 0; i < 2 && i < (int)U32AT(player, 0x920); i++)
            if (PTRAT(player, 0x928 + i * 8) == has)
                number = IN_HAND + i;
    if (has && PTRAT(has, 0) == GAME(A_FIRE) && PTRAT(has, 0x168))
    {
        for (i = 0; i < g_fire_count && g_fires[i].fire != has; i++)
            ;
        if (i < MOST_FIRES)
        {
            Fire *f = &g_fires[i];
            int fresh = i == g_fire_count;
            if (fresh)
            {
                memset(f, 0, sizeof *f);
                f->bright = F32AT(PTRAT(has, 0x168), 0x2C8);
                f->born = g_steps;
                memcpy(f->at, node + 0x64, sizeof f->at);
                g_fire_count++;
            }
            f->node = node;
            f->fire = has;
            f->number = number;
            f->since = g_steps;
            if (fresh)
            {
                const float *at = (const float *)(node + 0x64);
                int out = (number < IN_HAND || first) && Out(number, -1);
                for (i = 0; i < 8 && !out; i++)
                    if (g_gone[i].since && g_steps - g_gone[i].since < 250 && Near(g_gone[i].at, at))
                        g_gone[i].since = 0, out = 1;
                if (out)
                    Burn(f, 0);
            }
        }
    }
    else if (first && level && has && PTRAT(has, 0) == GAME(A_THING))
    {
        const float *shift = ShiftOf(has), *ball = (const float *)(has + 0x280);
        const WaterCell *cell = CellAt(level, ball[0] + shift[0], ball[2] + shift[2]);
        if (cell && ball[1] + shift[1] - ball[3] < cell->level && Heavy(has) < 1)
            Wake(has, 200);
    }
    for (i = 0; list && i <= last && last < 100000 && depth < 10; i++)
        if (list[i])
            Look(level, player, list[i], number, first, depth + 1);
}

/* level NULL — a dry one: a torch that was put out in another stays so, and is lit there */
static void Fires(const WaterLevel *level, BYTE *player, BYTE *scene, DWORD passed)
{
    static int faults;
    static BYTE *held[2];
    int i, k, first = passed == 10;
    if (faults > 5)
        return;
    for (i = 0; i < 2; i++)
    {
        BYTE *now = i < (int)U32AT(player, 0x920) ? PTRAT(player, 0x928 + i * 8) : NULL;
        if (now != held[i])
            /* taken, or let fall */
            held[i] = now, g_look_at = g_steps + 3;
    }
    __try
    {
        BYTE *root = PTRAT(PTRAT(scene, 0x3C8), 0), *lock = PTRAT(GAME(NODES_LOCK), 0);
        if ((first || passed % 120 == 70 || g_steps == g_look_at) && passed >= 10 && root && lock)
        {
            ((void (*)(BYTE *))GAME(0x1A410))(lock);
            __try
            {
                Look(level, player, root, 0, first, 0);
            }
            __except (EXCEPTION_EXECUTE_HANDLER)
            {
                Log("water fault look");
                faults++;
            }
            ((void (*)(BYTE *))GAME(0x1A430))(lock);
            /* (those that are no more in the level) */
            for (i = k = 0; i < g_fire_count; i++)
                if (g_steps == g_fires[i].since)
                    g_fires[k++] = g_fires[i];
                else if (g_fires[i].out)
                {
                    /* what has come in its place burns: it goes out; or it will come */
                    int j, old = 0;
                    for (j = 0; j < g_fire_count; j++)
                        if (g_fires[j].born == g_steps && !g_fires[j].out && Near(g_fires[j].at, g_fires[i].at))
                            break;
                    if (j < g_fire_count)
                    {
                        Burn(&g_fires[j], 0);
                        Out(g_fires[j].number, 1);
                        continue;
                    }
                    for (j = 1; j < 8; j++)
                        if (g_gone[j].since < g_gone[old].since)
                            old = j;
                    memcpy(g_gone[old].at, g_fires[i].at, 12);
                    g_gone[old].since = g_steps;
                    g_look_at = g_steps + 4;
                }
            g_fire_count = k;
            for (k = 0; k < 2; k++)
            {
                /* the mark of a hand follows what is in it */
                int out = 0;
                for (i = 0; i < g_fire_count; i++)
                    out |= g_fires[i].number == IN_HAND + k && g_fires[i].out;
                Out(IN_HAND + k, 0);
                if (out)
                    Out(IN_HAND + k, 1);
            }
        }
        for (i = passed % 8; i < g_fire_count; i += 8)
        {
            Fire *f = &g_fires[i];
            const float *at = (const float *)(f->node + 0x64);
            const WaterCell *cell;
            float here[4] = {-1, 0, 0, 0};
            int in;
            if (PTRAT(f->node, 0x160) != f->fire || PTRAT(f->fire, 0) != GAME(A_FIRE))
                continue;
            memcpy(f->at, at, sizeof f->at);
            if ((cell = level ? CellAt(level, at[0], at[2]) : NULL) != NULL)
                Between(level, at[0], at[2], here);
            in = cell && here[0] > 0 && at[1] < High(cell, at[0], at[2], here) + 4 && at[1] > cell->level - here[0] - 80;
            if (in)
                f->wet = g_steps;
            if (in && !f->out)
            {
                Burn(f, 0);
                Out(f->number, 1);
                Play(g_sizzle, at, 0.22f, 0.95f + 0.1f * Dice());
                Log("water puts out a fire at %.0f %.0f %.0f, of %X", at[0], at[1], at[2], f->number);
            }
            else if (!in && f->out && g_steps - f->wet > 3 * SECOND)
                /* another fire near by lights it again, when the water has run off it */
                for (k = 0; k < g_fire_count; k++)
                {
                    const float *by = (const float *)(g_fires[k].node + 0x64);
                    float dx, dy, dz;
                    if (k == i || g_fires[k].out || PTRAT(g_fires[k].node, 0x160) != g_fires[k].fire)
                        continue;
                    dx = by[0] - at[0];
                    dy = by[1] - at[1];
                    dz = by[2] - at[2];
                    if (dx * dx + dy * dy + dz * dz < 45 * 45)
                    {
                        Burn(f, 1);
                        Out(f->number, 0);
                        Log("water a fire is lit again at %.0f %.0f %.0f", at[0], at[1], at[2]);
                        break;
                    }
                }
        }
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        /* one of them has gone since the last look */
        g_fire_count = 0;
        faults++;
    }
}

/* ------------------------------------------------------------------ the ways of creatures */

#define TOO_DEEP 95.0f

/* deep water is no way for those the game leads by its map: the cost of the columns there (its search of a way takes 255 for a wall) */
static void Ways(const WaterLevel *level, BYTE *scene)
{
    BYTE *map = PTRAT(scene, 0x328) ? PTRAT(scene, 0x328) : PTRAT(GAME(NAVIGATION), 0);
    int w, h, r, c, i, k, layer, shut = 0;
    float base;
    if (!map || !PTRAT(map, 0x98) || !PTRAT(map, 0xA8))
        return;
    w = (int)U32AT(map, 0x10);
    h = (int)U32AT(map, 0x14);
    base = F32AT(map, 0x30);
    for (r = 0; r < level->rows; r++)
        for (c = 0; c < level->columns; c++)
        {
            const WaterCell *cell = &level->cells[r * level->columns + c];
            if (!cell->samples || (cell->flat && *(short *)cell->samples * 0.1f < TOO_DEEP))
                continue;
            for (k = 0; k < 20; k++)
                for (i = 0; i < 20; i++)
                {
                    float x = level->x + c * 600 + i * 30 + 15, z = level->z + r * 600 + k * 30 + 15;
                    int column = (int)floorf(x / 30) + w / 2, row = (int)floorf(z / 30) + h / 2;
                    const BYTE *s = SampleOf(level, (int)((x - level->x) / 20), (int)((z - level->z) / 20));
                    if (!s || *(short *)s * 0.1f < TOO_DEEP || column < 1 || row < 1 || column > w - 2 || row > h - 2)
                        continue;
                    for (layer = 0; layer < 2; layer++)
                    {
                        const BYTE *tops = PTRAT(map, 0x98 + layer * 8);
                        BYTE *cost = PTRAT(map, 0xA8 + layer * 8);
                        __int64 at = (__int64)row * w + column;
                        if (tops && cost && tops[at * 2 + 1] && tops[at * 2 + 1] * 10.0f + base < cell->level - TOO_DEEP + 20 && cost[at] != 255)
                            cost[at] = 255, shut++;
                    }
                }
        }
    Log("water shuts %d columns of the map", shut);
}

typedef char (*StraightFn)(BYTE *map, const float *from, float *to);
static StraightFn g_straight;

/* in the place of the question whether one comes straight to a place (FUN_1000c7ab0, by the table of the map): a creature stops at the edge of deep water */
static char Straight(BYTE *map, const float *from, float *to)
{
    char cut = g_straight(map, from, to);
    const WaterLevel *level = g_here;
    BYTE *player = PTRAT(GAME(PLAYER), 0);
    float dx, dz, n, last, d[4], begin = 0;
    int i, steps;
    const WaterCell *cell;
    if (!level || !player || (fabsf(from[0] - F32AT(player, 0xAB4)) < 45 && fabsf(from[2] - F32AT(player, 0xABC)) < 45))
        return cut;
    dx = to[0] - from[0];
    dz = to[2] - from[2];
    n = sqrtf(dx * dx + dz * dz);
    if (!(n > 1) || n > 20000)
        return cut;
    if ((cell = CellAt(level, from[0], from[2])) != NULL)
    {
        Between(level, from[0], from[2], d);
        begin = d[0];
    }
    steps = (int)(n / 30) + 1;
    last = 0;
    for (i = 1; i <= steps; i++)
    {
        float t = (float)i / steps, x = from[0] + dx * t, z = from[2] + dz * t;
        if ((cell = CellAt(level, x, z)) != NULL)
        {
            Between(level, x, z, d);
            /* (one who is in it already may come out; a pier over it is a way) */
            if (d[0] > TOO_DEEP && d[0] > begin + 5 && from[1] < cell->level + 25)
            {
                to[0] = from[0] + dx * last;
                to[2] = from[2] + dz * last;
                return 1;
            }
        }
        last = t;
    }
    return cut;
}

static void StraightWay(BYTE *scene)
{
    BYTE *map = PTRAT(scene, 0x328) ? PTRAT(scene, 0x328) : PTRAT(GAME(NAVIGATION), 0), *table = map ? PTRAT(map, 0) : NULL;
    DWORD old;
    if (g_straight || !table || PTRAT(table, 0x118) != GAME(0xC7AB0) || !VirtualProtect(table + 0x118, 8, PAGE_READWRITE, &old))
        return;
    g_straight = (StraightFn)PTRAT(table, 0x118);
    InterlockedExchangePointer((void *volatile *)(table + 0x118), (void *)Straight);
    VirtualProtect(table + 0x118, 8, old, &old);
}

/* ------------------------------------------------------------------ the surf */

/* how far the sea is from him, metres; below 0 — there is none */
static float SeaAway(const WaterLevel *level, float x, float z)
{
    float best = -1, at[4];
    int r, c;
    const WaterCell *own = CellAt(level, x, z);
    if (own && own->sea)
    {
        /* (out on the sea it breaks at the shore, but there is the sound of it all round) */
        Between(level, x, z, at);
        return at[1] > 0 ? min(at[1] / 100, 12) : min(-at[1] / 100, 33);
    }
    for (r = 0; r < level->rows; r++)
        for (c = 0; c < level->columns; c++)
        {
            const WaterCell *cell = &level->cells[r * level->columns + c];
            float x0 = level->x + c * 600, z0 = level->z + r * 600, dx = max(max(x0 - x, x - x0 - 600), 0), dz = max(max(z0 - z, z - z0 - 600), 0), away = sqrtf(dx * dx + dz * dz) / 100;
            if (cell->samples && cell->sea && (best < 0 || away < best))
                best = away;
        }
    return best < 0 ? -1 : best + 2;
}

/* one of ours round and round, as the game plays the sounds of the open air (FUN_1000ce830); want — how loud, 0 … 1; on — the level has water */
static void GoesRound(int k, float want, int on)
{
    static struct { BYTE *channel; LONG of; float loud; } rounds[ROUNDS];
    BYTE *mixer = PTRAT(GAME(MIXER), 0), *channel = rounds[k].channel;
    int sound = g_round_sounds[k];
    float loud = rounds[k].loud;
    if (!mixer || !*GAME(SOUND_ON) || sound <= 0)
        return;
    if (channel && (rounds[k].of != g_level || !on))
    {
        /* another level: ours goes, if the game has not emptied its mixer yet */
        if ((int)U32AT(channel, 0xC) == sound && (U32AT(channel, 0) & 0x4070) == 0x4070)
            ((void (*)(BYTE **))GAME(0xCD690))(&channel);
        rounds[k].channel = channel = NULL;
        rounds[k].loud = loud = 0;
    }
    rounds[k].of = g_level;
    if (!channel && want > 0.01f)
    {
        channel = ((BYTE * (*)(BYTE *)) GAME(0xCD520))(mixer);
        if (!channel || channel == GAME(0x2B3E00))
            return;
        U32AT(channel, 0xC) = (DWORD)sound;
        F32AT(channel, 0x10) = 0.001f;
        F32AT(channel, 0x14) = 1;
        F32AT(channel, 0x1C) = 20 * Dice();
        U32AT(channel, 0) |= 0x4074;
        rounds[k].channel = channel;
        Log("water %s is heard", Rounds[k].name);
    }
    if (!channel)
        return;
    loud += max(-Rounds[k].quick, min(Rounds[k].quick, want - loud));
    rounds[k].loud = loud;
    /* (the game takes the loudness of every channel anew in each frame. Its mark 4 is no word that something has changed but "from the beginning": till 0.9.77 it was set here, and the surf stumbled whenever he
       came nearer to the sea or went from it - the user's point 79) */
    F32AT(channel, 0x10) = loud * Rounds[k].loud;
}

/* the water round him: the sea by how far it is, a pond by how much of it there is near, a brook where still water goes down to lower water; under water all of it is far away. Once a frame */
static void Around(const WaterLevel *level, float x, float z)
{
    float away, sea = 0, pond = 0, brook = 0, under = 0;
    int r, c, i;
    if (level)
    {
        away = SeaAway(level, x, z);
        sea = away < 0 ? 0 : away < 4 ? 1 : max(0, 1 - (away - 4) / 52);
        sea *= sea;
        for (r = max(0, (int)((z - level->z) / 600) - 3); r < level->rows && level->z + r * 600 < z + 1500; r++)
            for (c = max(0, (int)((x - level->x) / 600) - 3); c < level->columns && level->x + c * 600 < x + 1500; c++)
            {
                const WaterCell *cell = &level->cells[r * level->columns + c];
                float dx = level->x + c * 600 + 300 - x, dz = level->z + r * 600 + 300 - z, near_ = 1 - max(0, sqrtf(dx * dx + dz * dz) - 300) / 1400;
                if (cell->samples && !cell->sea && near_ > 0)
                    pond += cell->wet * 36 * near_ * near_;
            }
        pond = min(1, sqrtf(pond / 90));
        for (i = 0; i < level->fall_count; i++)
        {
            const WaterFall *f = &level->falls[i];
            float d2 = (f->x - x) * (f->x - x) + (f->z - z) * (f->z - z), far_ = sqrtf(d2) / 2600;
            if (far_ < 1)
                brook = max(brook, min(1, 0.5f + f->drop / 60) * (1 - far_) / (1 + d2 / (420 * 420)));
        }
        if (g_head_under && g_steps - g_head_under < 8)
        {
            under = 1;
            sea *= 0.22f;
            pond *= 0.15f;
            brook *= 0.2f;
        }
    }
    GoesRound(SURF, sea, level != NULL);
    GoesRound(LAKE, pond * (1 - 0.7f * brook) * (1 - 0.8f * sea), level != NULL);
    GoesRound(BROOK, brook, level != NULL);
    GoesRound(UNDER, under, level != NULL);
}

/* ------------------------------------------------------------------ once a frame */

/* how high the water lies about a place: that of the nearest cell with some */
static float HighAbout(const WaterLevel *level, float x, float z)
{
    int r, c;
    float best = 1e18f, high = 0;
    for (r = 0; r < level->rows; r++)
        for (c = 0; c < level->columns; c++)
        {
            const WaterCell *cell = &level->cells[r * level->columns + c];
            float dx = level->x + c * 600 + 300 - x, dz = level->z + r * 600 + 300 - z, away = dx * dx + dz * dz;
            if (cell->samples && away < best)
                best = away, high = cell->level;
        }
    return high;
}

/* how high the sheet of the sea lies that goes on past the rim of the level he is in; -1e9 — there is none */
float WaterSea(void)
{
    static const WaterLevel *of;
    static float high = -1e9f;
    const WaterLevel *here = g_here;
    int i;
    if (here != of)
    {
        of = here;
        high = -1e9f;
        for (i = 0; here && here->open && i < here->columns * here->rows && high < -1e8f; i++)
            if (here->cells[i].samples && here->cells[i].sea)
                high = SheetOf(&here->cells[i]);
    }
    return high;
}

/* how strong the light of the sun is (the scene's environment, eck_sky.c): 0 — there is none, 1 — a clear noon */
static float SunNow(const BYTE *scene)
{
    static float told = -1;
    const BYTE *env = PTRAT(scene, 0x1C08), *sun = env ? PTRAT(env, 0xF8) : NULL;
    const float *c = sun ? (const float *)(sun + 0x1D8) : NULL;
    float lum = c ? c[0] * 0.3f + c[1] * 0.6f + c[2] * 0.1f : 0;
    if (fabsf(lum - told) > 0.3f)
        Log("water in the light of %.2f", told = lum);
    return max(0, min(1, lum / 3));
}

/* what has moved in the water since the last frame, the strongest first */
static int Stirs(WaterStir *stirs)
{
    static Shown was[MOST_WET], now[MOST_WET];
    static int was_count;
    int n, i, k, count = 0;
    float worth[MOST_STIRS];
    EnterCriticalSection(&g_lock);
    n = g_shown_count;
    memcpy(now, g_shown, n * sizeof *now);
    LeaveCriticalSection(&g_lock);
    for (i = 0; i < n; i++)
    {
        float dx, dz, how;
        const Shown *before = NULL;
        WaterStir s;
        for (k = 0; k < was_count && !before; k++)
            if (was[k].body == now[i].body)
                before = &was[k];
        if (!before)
            continue;
        dx = now[i].x - before->x;
        dz = now[i].z - before->z;
        how = sqrtf(dx * dx + dz * dz) * now[i].push + 20 * fabsf(now[i].push - before->push) + 6 * now[i].foam;
        if (how < 0.05f || dx * dx + dz * dz > 200 * 200)
            continue;
        if (count == MOST_STIRS && how <= worth[MOST_STIRS - 1])
            continue;
        s.from[0] = before->x;
        s.from[1] = before->z;
        s.to[0] = now[i].x;
        s.to[1] = now[i].z;
        s.wide = now[i].wide;
        s.was = before->push;
        s.now = now[i].push;
        s.foam = now[i].foam;
        for (k = count < MOST_STIRS ? count++ : MOST_STIRS - 1; k > 0 && worth[k - 1] < how; k--)
        {
            worth[k] = worth[k - 1];
            stirs[k] = stirs[k - 1];
        }
        worth[k] = how;
        stirs[k] = s;
    }
    memcpy(was, now, n * sizeof *was);
    was_count = n;
    return count;
}

static char Frame(void *data)
{
    static LONG level;
    static DWORD last;
    static int anew, on = 1, kept;
    __try
    {
        if (!kept)
        {
            kept = 1;
            KeepWith(&KeptTorches);
        }
        BYTE *player = PTRAT(GAME(PLAYER), 0), *scene = player ? SceneOf(player) : NULL;
        const WaterLevel *here = g_here;
        DWORD now = U32AT(GAME(TIME_NOW), 0), passed = now - last;
        last = now;
        if (g_level != level)
        {
            level = g_level;
            anew = 1;
            WaterDrawAnew();
        }
        if (level && here && scene && *(volatile DWORD *)GAME(IN_LEVEL))
        {
            WaterStir stirs[MOST_STIRS];
            LONG word = InterlockedExchange(&g_word, 0);
            float x = F32AT(player, 0xB34), z = F32AT(player, 0xB3C);
            int count = Stirs(stirs);
            Sounds();
            if (on)
                on = WaterDraw(&g_look, here, anew, HighAbout(here, x, z), SunNow(scene), stirs, count, now, passed > 1000 ? 0 : passed);
            anew = 0;
            Around(here, x, z);
            if (word > 0 && word <= SAYS && g_say[word - 1])
                ((char (*)(const char *, DWORD))GAME(0x1C2D60))(WordsEnglish() && g_say_en[word - 1] ? g_say_en[word - 1] : g_say[word - 1], 0);
        }
        else
            Around(NULL, 0, 0);
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("water fault draw");
        return 0;
    }
    ((QueueFn)GAME(0x1A890))(GAME(MAIN_QUEUE), Frame, data);
    return 0;
}

/* ------------------------------------------------------------------ before each step of the world */

/* another level: whoever was in the old one is gone with it, but the player */
static void Anew(BYTE *player, BYTE *scene, LONG level)
{
    const WaterLevel *here = NULL;
    int i;
    for (i = 0; i < MOST_PEOPLE; i++)
        if (g_waders[i].who == player && player)
            HandsOff(&g_waders[i]);
    memset(g_waders, 0, sizeof g_waders);
    memset(g_wet, 0, sizeof g_wet);
    g_fire_count = 0;
    for (i = 0; level && i < g_level_count; i++)
        if (g_levels[i].locale == *(DWORD *)GAME(LOCALE))
            here = &g_levels[i];
    if (here && scene)
        StraightWay(scene);
    g_here = here;
    InterlockedExchange(&g_level, level);
}

static char Step(void *data)
{
    static DWORD began, clock;
    static int faults;
    static BYTE *moves;                 /* the solver whose list is that of this world */
    __try
    {
        BYTE *player = PTRAT(GAME(PLAYER), 0), *scene = player ? SceneOf(player) : NULL, *world = player ? PTRAT(player, 0x4D0) : NULL;
        LONG level = (LONG)LevelNow(scene);
        const WaterLevel *here;
        DWORD now = SIM_NOW();
        if (level != g_level)
        {
            Anew(player, scene, level);
            began = g_steps;
            clock = now - 1;
            moves = NULL;
        }
        here = g_here;
        if (!here && now != clock && faults < 20 && scene && world && *(volatile DWORD *)GAME(IN_LEVEL) && AnyOut())
        {
            clock = now;
            g_steps++;
            g_seconds = (now % 3600000) / 1000.0f;
            Fires(NULL, player, scene, g_steps - began);
        }
        /* (one thread makes the steps of all worlds in turn: the small one of an open bag is not ours) */
        if (here && now != clock && faults < 20 && scene && world && *(volatile DWORD *)GAME(IN_LEVEL))
        {
            BYTE *solver = PTRAT(world, 0xE8), *others = PTRAT(world, 0xE0), **moving = solver ? (BYTE **)PTRAT(solver, 0xB8) : NULL, **all = others ? (BYTE **)PTRAT(others, 0x110) : NULL;
            int n = moving ? (int)U32AT(solver, 0xAC) : 0, i, shown = 0;
            clock = now;
            g_steps++;
            g_seconds = (now % 3600000) / 1000.0f;
            g_near[0] = F32AT(player, 0xB34);
            g_near[1] = F32AT(player, 0xB3C);
            /* (the map is there some steps after the level) */
            if (g_steps - began == 60)
                Ways(here, scene);
            /* the solver writes that list in a step: before the first one of a new world it still tells of the bodies of the old, however long the world has stood (SEEN: a save opened again on the
               island). So it is emptied, and says something again when a step has been made */
            if (solver && moves != solver)
            {
                U32AT(solver, 0xAC) = 0;
                moves = solver;
                n = 0;
            }
            for (i = 0; i < n && i < 8192 && g_steps - began > 2; i++)
                if (moving[i])
                    Body(here, moving[i]);
            n = all ? (int)U32AT(others, 0x10C) : 0;
            for (i = 0; i < n && i < 1024; i++)
                if (all[i] && PTRAT(all[i], 0) == GAME(A_CHARACTER) && !NetLed(all[i]))
                    Person(here, all[i], all[i] == player);
            for (i = 0; i < MOST_PEOPLE; i++)
                if (g_waders[i].who && !g_waders[i].old && g_steps - g_waders[i].seen > 5)
                    g_waders[i].who = NULL;
            Fires(here, player, scene, g_steps - began);
            Breaking(here, player);
            EnterCriticalSection(&g_lock);
            for (i = 0; i < MOST_WET; i++)
                if (g_wet[i].body && g_steps - g_wet[i].seen < 3)
                {
                    Shown *s = &g_shown[shown++];
                    s->body = g_wet[i].body;
                    s->x = g_wet[i].at[0];
                    s->z = g_wet[i].at[2];
                    s->wide = g_wet[i].wide;
                    s->push = g_wet[i].push;
                    s->foam = g_wet[i].foam;
                }
            g_shown_count = shown;
            LeaveCriticalSection(&g_lock);
        }
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        /* how it looks goes on; what happens in it — not for ever */
        faults++;
        Log("water fault step");
    }
    ((QueueFn)GAME(0x1A890))(GAME(SIM_QUEUE), Step, data);
    return 0;
}

/* called once from the module's thread */
void WaterStart(BYTE *image, const wchar_t *dir)
{
    if (!Load(dir) || !PlacesRight(image, Places, sizeof Places / sizeof Places[0], "water") || !QueuesReady())
        return;
    InitializeCriticalSection(&g_lock);
    Log("water on levels=%d floats=%d", g_level_count, g_float_count);
    ((QueueFn)GAME(0x1A890))(GAME(SIM_QUEUE), Step, NULL);
    ((QueueFn)GAME(0x1A890))(GAME(MAIN_QUEUE), Frame, NULL);
}
