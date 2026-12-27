/*
 * What chests and people hold, in a game together (spec §16): what one takes out of a chest or off somebody who lies there is gone for everybody, what is put in is there for everybody.
 *
 * The game rolls what is in a chest while it loads the level, every copy its own: a guest is told by the host what is in each. Later only the changes go round — this is gone, this has
 * come — so that two hands in one chest do not put back what the other has taken.
 *
 * The players themselves hold things like everybody else (0.9.81): what one of them puts on, takes into his hands or into his bag is told to the others, and what another does with it — takes it off him who has
 * fallen, gives him something through his window — is told to him, and his own game does it with his own body.
 *
 * A chest keeps its things in the record of its object (part 0x20000 among those of the level's base), a character in his own: the bag, what he wears, what he holds. The window of either has a
 * list of its own while it is open, and the game writes it back when the window closes; here it is written back as soon as it changes.
 *
 * Everything here runs in the main thread, as the windows do.
 */
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <math.h>
#include <stdlib.h>
#include <string.h>
#include "eck_net.h"
#include "eck_mend.h"

#define MOST_HOLDERS 1024
#define MOST_ROWS 400
#define MOST_MESSAGE 0x40000
#define STORE 0x20000           /* the part of a record with what is inside */
#define UI 0x49A960             /* +0x70 — what the mouse drags: 0xFB01, 0xFB02 — a thing */
#define STORES 0x499790         /* the windows of chests: +0xA8 — how many, +0xB0 — their list */
#define FIGURES 0x499780        /* the windows with a character */
#define PICTURES 0x4EFB40       /* the pictures of things in the windows */

enum { OF_STORE = 9 };          /* besides OF_PLAYER, OF_CREATURE */
enum { IN_BAG, WORN, HAND };    /* where in a holder; HAND + 0 … 3: the two hands, then the second pair of things for them */

static const Site Places[] = {
    {"StoreKeep", 0x10A3A0, 24, "55 48 89 E5 48 8D A4 24 50 FF FF FF 48 89 9D 70 FF FF FF 48 89 4D F0 88"},
    {"StoreFill", 0x10A680, 24, "53 57 56 41 54 41 55 41 56 48 8D A4 24 28 FF FF FF 48 89 CB 89 D6 89 B3"},
    {"StoreFit", 0x10F950, 24, "53 56 8B 05 E8 6A 1A 00 D1 E8 8B 91 58 01 00 00 83 EA 01 85 D2 0F 8C F9"},
    {"PictureGone", 0x1079E0, 24, "53 57 56 41 54 48 8D 64 24 D8 48 89 CB 48 89 D6 45 31 E4 83 3E 01 0F 82"},
    {"BagKeep", 0x109900, 24, "53 56 48 8D 64 24 B8 66 0F 7F 74 24 30 48 89 CB 48 89 D6 F3 0F 10 35 25"},
    {"BagShow", 0x109CC0, 24, "53 57 56 41 54 41 55 41 56 48 8D A4 24 08 FF FF FF 48 89 CB 49 89 D4 E8"},
    {"WornShow", 0x10AA90, 24, "53 57 56 41 54 41 55 41 56 41 57 48 8D 64 24 C0 48 89 4C 24 20 48 89 D3"},
    {"SetLength", 0xB8E0, 24, "55 48 89 E5 48 8D A4 24 70 FF FF FF 48 89 5D 98 48 89 7D A0 48 89 75 A8"},
    {"Dress", 0xF1420, 24, "53 48 8D 64 24 D0 48 89 CB 48 8D 4C 24 20 BA 20 00 00 00 E8 38 D9 F1 FF"},
    {"Normal", 0x112540, 24, "53 57 56 41 54 41 55 48 8D 64 24 E0 48 89 CB 8B 43 54 25 00 FF 00 00 0F"},
    {"HandsSwap", 0x1360F0, 24, "55 48 89 E5 48 8D A4 24 60 FF FF FF 48 89 5D 88 48 89 4D F8 88 55 F0 90"},
    {"WorkAdd", 0x25D3B0, 24, "53 48 8D 64 24 C0 48 89 4C 24 20 48 89 54 24 28 4C 89 44 24 30 48 8D 54"},
    {"ItemData", 0x1048E0, 24, "55 48 89 E5 48 8D 64 24 B0 48 89 5D D0 48 89 4D E8 89 55 F8 4C 89 45 F0"},
    {"ItemIndex", 0x104660, 24, "53 57 56 B8 FF FF FF FF 45 31 DB 44 8B 41 08 41 83 E8 01 EB 4E 0F 1F 00"},
    {"ItemGone", 0x102520, 24, "53 57 56 48 8D 64 24 C0 89 CB 89 D8 25 00 00 00 80 76 09 48 8B 35 F6 D3"},
    {"WornNow", 0x1216F0, 24, "53 57 56 41 54 41 55 48 8D 64 24 E0 48 85 C9 0F 84 DC 00 00 00 0F 1F 00"},
};

typedef struct { DWORD number, marks; short x, y; } Kept;   /* as the game keeps them */
typedef struct { BYTE where, gone; DWORD number, marks, sum; short x, y; } Row;     /* sum — of what is written of the thing */

typedef struct
{
    int of;                     /* OF_STORE, OF_CREATURE, OF_PLAYER; 0 — free */
    DWORD id;                   /* the number of the chest's record; of the character; the place of the player */
    int count, seen;            /* seen — its window was open so many looks ago; 0 — it was not */
    DWORD shown;                /* what the window had */
    DWORD worn_told;            /* when it was last told how worn his things are */
    int lay;                    /* he has lain without feeling: what was told of his hands meanwhile is still to be done */
    Row *rows;                  /* what everybody knows of it */
} Holder;

static Holder *g_holders;
static int g_holder_count, g_on;
static volatile LONG g_going, g_turn;    /* the level is there; the number of its watch */
static BYTE *g_level;

/* ------------------------------------------------------------------ work for the main thread */

/* The game's queue for its main thread has room for 127 jobs, and one that finds none is lost without a word (FUN_10001a890): whoever joins a level brings hundreds. So the network has a queue
   of its own; the game's holds one job that goes through it once a frame, for so long as nobody sees */
typedef struct Job { struct Job *next; JobFn fn; void *data; } Job;
static Job *g_first, **g_last = &g_first;
static CRITICAL_SECTION g_jobs;
static volatile LONG g_pump, g_job_count;
static volatile DWORD g_pumped;

void Later(JobFn fn, void *data)
{
    Job *j = (Job *)malloc(sizeof *j);
    if (!j)
        return;
    j->next = NULL;
    j->fn = fn;
    j->data = data;
    EnterCriticalSection(&g_jobs);
    *g_last = j;
    g_last = &j->next;
    g_job_count++;
    LeaveCriticalSection(&g_jobs);
}

static Job *Next(void)
{
    Job *j;
    EnterCriticalSection(&g_jobs);
    j = g_first;
    if (j)
    {
        g_first = j->next;
        if (!g_first)
            g_last = &g_first;
        g_job_count--;
    }
    LeaveCriticalSection(&g_jobs);
    return j;
}

/* the main thread: the level goes. Those that are there now, each once, however long it takes */
void LaterAll(void)
{
    LONG n = g_job_count;
    Job *j;
    while (n-- > 0 && (j = Next()) != NULL)
    {
        __try
        {
            j->fn(j->data);
        }
        __except (EXCEPTION_EXECUTE_HANDLER)
        {
            Log("stores fault the last jobs");
        }
        free(j);
    }
}

static char Pump(void *data)
{
    LARGE_INTEGER began, now, second;
    LONG n = g_job_count;
    if ((LONG)(LONG_PTR)data != g_pump)
        return 0;
    g_pumped = GetTickCount();
    QueryPerformanceFrequency(&second);
    QueryPerformanceCounter(&began);
    /* (what puts itself there again waits for the next frame) */
    while (n-- > 0)
    {
        Job *j = Next();
        if (!j)
            break;
        j->fn(j->data);
        free(j);
        QueryPerformanceCounter(&now);
        if ((now.QuadPart - began.QuadPart) * 1000 > second.QuadPart * 6)
            break;
    }
    ((QueueFn)GAME(0x1A890))(GAME(MAIN_QUEUE), Pump, data);
    return 0;
}

/* the world's thread, now and then: is it still there (the game's queue may have been full) */
void LaterWatch(void)
{
    if (GetTickCount() - g_pumped > 1500)
    {
        g_pumped = GetTickCount();
        ((QueueFn)GAME(0x1A890))(GAME(MAIN_QUEUE), Pump, (void *)(LONG_PTR)InterlockedIncrement(&g_pump));
    }
}

void LaterBegin(void) { InitializeCriticalSection(&g_jobs); }

/* ------------------------------------------------------------------ the game's worker */

/* Characters, clothes and things are made in a thread of their own (FUN_10025bd50), which reads the records of things where they lie: nothing is to be written there meanwhile, and nothing
   of the kind made in the main thread (SEEN: «Error generating character», an exception in the world's step). So whatever does that waits till the worker has nothing to do.
   Its queues: the clothes 0x5B3A60, the characters 0x5B39C0, the things 0x5B3A00, each — the first, the one after the last. A dress is taken out of its queue before it is sewn: these are counted */
typedef char (*WorkFn)(void *work, void *done, void *data);
typedef struct { void (*work)(void *), (*done)(void *), *data; } Work;
#define WORK 0x499910

static WorkFn g_work;
static volatile LONG g_sewn;

static void Works(void *data) { ((Work *)data)->work(((Work *)data)->data); }

static void Worked(void *data)
{
    Work *w = (Work *)data;
    if (w->done)
        w->done(w->data);
    free(w);
    InterlockedDecrement(&g_sewn);
}

static char OnWork(void *work, void *done, void *data)
{
    Work *w = (Work *)malloc(sizeof *w);
    if (!w)
        return g_work(work, done, data);
    *(void **)&w->work = work;
    *(void **)&w->done = done;
    w->data = data;
    InterlockedIncrement(&g_sewn);
    return g_work((void *)Works, (void *)Worked, w);
}

/* The worker itself (0x5B3B20) has two lists beside them: the objects of a level that is read (+0x9C of +0x88), and everybody of the level, who are dressed one after another, the nearest first, while the player walks
   about already (+0x60 of +0x50; the finished wait in the queue 0x5B3AA0 till the main thread takes them over). Till 0.9.82 nobody asked for those. SEEN: a guest came to the host, ten of his own creatures were sent
   away a second after his level had begun, and his game fell at an empty address in the middle of the dressing of another (FUN_100289550) */
int WorkerDresses(void)
{
    const BYTE *worker = PTRAT(GAME(0x5B3B20), 0);
    if (*(volatile int *)GAME(0x5B3AA0) != *(volatile int *)GAME(0x5B3AA4))
        return 1;
    return worker && (*(volatile int *)(worker + 0x60) < *(volatile int *)(worker + 0x50) || *(volatile int *)(worker + 0x9C) < *(volatile int *)(worker + 0x88));
}

static int Busy(void)
{
    static const DWORD Queues[] = {0x5B3A60, 0x5B39C0, 0x5B3A00};
    int i;
    for (i = 0; i < sizeof Queues / sizeof Queues[0]; i++)
        if (*(volatile int *)GAME(Queues[i]) != *(volatile int *)GAME(Queues[i] + 4))
            return 1;
    return g_sewn != 0 || WorkerDresses();
}

/* Objects have left the scene and are still to be deleted, with what they share with others of their kind: the game does that at the end of a frame (FUN_10005b170: the queue +0x3D0…+0x3D4, the list +0x1BE4). Till then
   the worker is given nothing that is alike. (No longer than a moment: one that is still looked at stays in the list) */
#define SCENE_NOW 0x4F0BD0
static int Deleting(void)
{
    static volatile DWORD since;
    const BYTE *scene = PTRAT(GAME(SCENE_NOW), 0);
    DWORD now = GetTickCount() | 1;
    if (!scene || (*(volatile DWORD *)(scene + 0x3D0) == *(volatile DWORD *)(scene + 0x3D4) && *(volatile int *)(scene + 0x1BE4) <= 0))
    {
        since = 0;
        return 0;
    }
    if (!since)
        since = now;
    return Elapsed(now, since) < 300;
}

int WorkerFree(void) { return !Busy() && !Deleting(); }
int WorkerIdle(void) { return !LevelGoes() && WorkerFree(); }

/* 1 — an object may leave the scene: the worker has nothing to do, and the thread that finds how the light falls (0x56B2C0; +0x58: 2 — it waits; +0x48 — how many objects it goes through)
   does not go through them (SEEN: it read an object that was no more). For the main thread, which gives both their work */
int LeavesNow(void)
{
    BYTE *light = PTRAT(GAME(0x56B2C0), 0);
    if (Busy())
        return 0;
    if (!light || ((U32AT(light, 0x58) & 2) && !U32AT(light, 0x48)))
        return 1;
    LightHurries();
    return 0;
}

/* (the game sets the place while it begins: this is called when there is a level) */
static void WorkerWatch(void)
{
    if (!g_work && PTRAT(GAME(WORK), 0) == GAME(0x25D3B0))
    {
        g_work = (WorkFn)PTRAT(GAME(WORK), 0);
        PTRAT(GAME(WORK), 0) = (BYTE *)OnWork;
    }
}

/* ------------------------------------------------------------------ one thing, another number in every copy */

/* A thing with a record of its own (a chest too) has a number in every copy, and no two of them give it the same. So whoever tells of it first gives it a name: the tag of his copy and the number it has there. The
   others keep the name beside the number it has got with them, and tell of it by that name, whoever has it by then. (Till 0.9.80 it was known by its content: a shirt torn a little in one game was not found in the
   other and stayed there as well, and a second sword of a kind got the number of the first: one record for two.) The game gives the number of a record that is gone to the next one, so a name goes with its record.
   The names hold for one visit to a level: all is told anew there. Every thread */
typedef struct { DWORD tag, number, here; int next_name, next_here; } Named;
#define CHAINS 1024
static Named *g_names;
static int g_name_count, g_name_room, g_name_free = -1, g_by_name[CHAINS], g_by_here[CHAINS];
static CRITICAL_SECTION g_names_lock;
static DWORD g_tag;             /* of this copy */

static unsigned Chain(DWORD a, DWORD b) { return ((a * 2654435761u) ^ (b * 2246822519u)) >> 22; }

static DWORD Fresh(void)
{
    static DWORD last;
    LARGE_INTEGER now;
    QueryPerformanceCounter(&now);
    last = Hash(Hash(2166136261u ^ last, &now, sizeof now), &g_names, sizeof g_names) ^ GetCurrentProcessId() * 2654435761u;
    return last ? last : 1;
}

static int NameAt(DWORD tag, DWORD number)
{
    int i;
    for (i = g_by_name[Chain(tag, number)]; i >= 0 && (g_names[i].tag != tag || g_names[i].number != number); i = g_names[i].next_name)
        ;
    return i;
}

static int HereAt(DWORD here)
{
    int i;
    for (i = g_by_here[Chain(here, 0)]; i >= 0 && g_names[i].here != here; i = g_names[i].next_here)
        ;
    return i;
}

static void Unname(int i)
{
    int *p;
    if (i < 0)
        return;
    for (p = &g_by_name[Chain(g_names[i].tag, g_names[i].number)]; *p >= 0 && *p != i; p = &g_names[*p].next_name)
        ;
    if (*p == i)
        *p = g_names[i].next_name;
    for (p = &g_by_here[Chain(g_names[i].here, 0)]; *p >= 0 && *p != i; p = &g_names[*p].next_here)
        ;
    if (*p == i)
        *p = g_names[i].next_here;
    g_names[i].here = 0;
    g_names[i].next_name = g_name_free;
    g_name_free = i;
}

static void Name(DWORD tag, DWORD number, DWORD here)
{
    int i, *p;
    Unname(NameAt(tag, number));
    Unname(HereAt(here));
    if (g_name_free < 0)
    {
        Named *more;
        if (g_name_count == g_name_room)
        {
            more = (Named *)realloc(g_names, (size_t)(g_name_room ? g_name_room * 2 : 1024) * sizeof *more);
            if (!more)
                return;
            g_names = more;
            g_name_room = g_name_room ? g_name_room * 2 : 1024;
        }
        g_names[g_name_count].next_name = -1;
        g_name_free = g_name_count++;
    }
    i = g_name_free;
    g_name_free = g_names[i].next_name;
    g_names[i].tag = tag;
    g_names[i].number = number;
    g_names[i].here = here;
    p = &g_by_name[Chain(tag, number)];
    g_names[i].next_name = *p;
    *p = i;
    p = &g_by_here[Chain(here, 0)];
    g_names[i].next_here = *p;
    *p = i;
}

DWORD StoreTag(void) { return g_tag; }

/* a thing of another copy is this one of ours */
void StoreSame(DWORD tag, DWORD number, DWORD here)
{
    if (!(number & 0xC0000000) || !(here & 0xC0000000) || (tag == g_tag && number == here))
        return;
    EnterCriticalSection(&g_names_lock);
    Name(tag, number, here);
    LeaveCriticalSection(&g_names_lock);
}

/* the number here of what has that name; 0 — nobody has told of it yet */
static DWORD Here(DWORD tag, DWORD number)
{
    const BYTE *data;
    DWORD size, flags, here;
    int i;
    if (!(number & 0xC0000000))
        return number;
    EnterCriticalSection(&g_names_lock);
    i = NameAt(tag, number);
    here = i >= 0 ? g_names[i].here : tag == g_tag && HereAt(number) < 0 ? number : 0;
    LeaveCriticalSection(&g_names_lock);
    return here && ItemRead(here, &data, &size, &flags) ? here : 0;
}

void StoreName(DWORD here, DWORD *tag, DWORD *number)
{
    int i;
    *tag = 0;
    *number = here;
    if (!(here & 0xC0000000))
        return;
    EnterCriticalSection(&g_names_lock);
    i = HereAt(here);
    *tag = i >= 0 ? g_names[i].tag : g_tag;
    *number = i >= 0 ? g_names[i].number : here;
    LeaveCriticalSection(&g_names_lock);
}

/* a record goes: whatever gets its number next is another thing */
typedef void (*ItemGoneFn)(DWORD number);
static ItemGoneFn g_item_gone;
static void OnItemGone(DWORD number)
{
    if (g_going && (number & 0xC0000000))
    {
        EnterCriticalSection(&g_names_lock);
        Name(Fresh(), number, number);
        LeaveCriticalSection(&g_names_lock);
    }
    g_item_gone(number);
}

/* ------------------------------------------------------------------ the record of a chest */

static BYTE *Base(void) { return PTRAT(GAME(0x4EF930), 0); }

static int PartOf(const BYTE *data, DWORD size, DWORD tag, DWORD *at, DWORD *length)
{
    DWORD k = 0, t, n;
    while (k + 8 <= size)
    {
        memcpy(&t, data + k, 4);
        memcpy(&n, data + k + 4, 4);
        if (n < 8 || n > size - k)
            return 0;
        if (t == tag)
        {
            *at = k;
            *length = n;
            return 1;
        }
        k += n;
    }
    return 0;
}

static int StoreRows(DWORD id, Row *out)
{
    const BYTE *data;
    DWORD size, flags, at, length;
    int n, i;
    if (!ItemRead(id, &data, &size, &flags) || !PartOf(data, size, STORE, &at, &length) || length < 32)
        return -1;
    memcpy(&n, data + at + 0x1C, 4);
    if (n < 0 || n > MOST_ROWS || length < 32 + (DWORD)n * 12)
        return -1;
    for (i = 0; i < n; i++)
    {
        Kept k;
        memcpy(&k, data + at + 32 + i * 12, 12);
        out[i].where = IN_BAG;
        out[i].gone = 0;
        out[i].sum = 0;
        out[i].number = k.number;
        out[i].marks = k.marks;
        out[i].x = k.x;
        out[i].y = k.y;
    }
    return n;
}

static void StoreGets(DWORD id, const Row *rows, int n)
{
    const BYTE *data;
    BYTE *fresh;
    DWORD size, flags, at, length, now = 32 + (DWORD)n * 12;
    int i;
    if (!ItemRead(id, &data, &size, &flags) || !PartOf(data, size, STORE, &at, &length) || length < 32)
        return;
    fresh = (BYTE *)malloc(size - length + now);
    if (!fresh)
        return;
    memcpy(fresh, data, at + 32);
    memcpy(fresh + at + 4, &now, 4);
    memcpy(fresh + at + 0x1C, &n, 4);
    for (i = 0; i < n; i++)
    {
        Kept k;
        k.number = rows[i].number;
        k.marks = rows[i].marks;
        k.x = rows[i].x;
        k.y = rows[i].y;
        memcpy(fresh + at + 32 + i * 12, &k, 12);
    }
    memcpy(fresh + at + now, data + at + length, size - at - length);
    ItemWrite(id, fresh, size - length + now);
    free(fresh);
}

/* ------------------------------------------------------------------ the record of a character */

static int Mine(int of, DWORD id) { return of == OF_PLAYER && (int)id == WireMe(); }

static BYTE *Who(int of, DWORD id)
{
    BYTE *who = of == OF_CREATURE ? NetBody(0, OF_CREATURE, id) : NULL;
    if (of == OF_PLAYER)
        return Mine(of, id) ? NetMine() : id < MAX_PLAYERS ? NetBody((int)id, OF_PLAYER, id) : NULL;
    /* (a guest's own number for somebody may be the host's for another) */
    return who ? who : of == OF_CREATURE && g_level && WireMe() <= 0 ? PersonById(g_level, id) : NULL;
}

static int PersonRows(const BYTE *who, Row *out)
{
    const BYTE *r = PTRAT(who, 0x10A0);
    int bag = (int)U32AT(r, 0xF0), worn = (int)U32AT(r, 0x84), n = 0, i;
    if (bag < 0 || worn < 0 || bag + worn + 4 > MOST_ROWS)
        return -1;
    memset(out, 0, (size_t)(bag + worn + 4) * sizeof *out);
    for (i = 0; i < bag; i++, n++)
    {
        const Kept *k = (const Kept *)PTRAT(r, 0xF8) + i;
        out[n].number = k->number;
        out[n].marks = k->marks;
        out[n].x = k->x;
        out[n].y = k->y;
    }
    for (i = 0; i < worn; i++, n++)
    {
        out[n].where = WORN;
        out[n].number = U32AT(PTRAT(r, 0x88), i * 8);
        out[n].marks = U32AT(PTRAT(r, 0x88), i * 8 + 4);
    }
    for (i = 0; i < 4; i++)
        if (U32AT(r, 0x64 + i * 8))
        {
            out[n].where = (BYTE)(HAND + i);
            out[n].number = U32AT(r, 0x64 + i * 8);
            out[n++].marks = U32AT(r, 0x64 + i * 8 + 4);
        }
    for (i = 0; i < n; i++)
    {
        const BYTE *data;
        DWORD size, flags;
        if ((out[i].number & 0xC0000000) && ItemRead(out[i].number, &data, &size, &flags))
            out[i].sum = Hash(2166136261u, data, size) | 1;
    }
    return n;
}

typedef void (*SetLengthFn)(void *list, const void *what, __int64 dimensions, __int64 *length);

/* what is in his hands becomes what his record says, as the game does it (the second half of FUN_100136540): one who lies without feeling keeps what is there */
#define WHO(of, id) ((void *)((ULONG_PTR)(of) << 32 | (DWORD)(id)))
static int Held(const BYTE *who, DWORD has[2])
{
    int i;
    has[0] = has[1] = 0;
    for (i = 0; i < 2; i++)
        if (PTRAT(who, 0xE88 + i * 8) && (!i || PTRAT(who, 0xE90) != PTRAT(who, 0xE88)))
            has[i] = U32AT(PTRAT(PTRAT(who, 0xE88 + i * 8), 0x18), 0x180);
    return U32AT(PTRAT(who, 0x10A0), 0x64) == has[0] && U32AT(PTRAT(who, 0x10A0), 0x6C) == has[1];
}

static char Hands(void *data)
{
    int of = (int)((ULONG_PTR)data >> 32);
    DWORD id = (DWORD)(ULONG_PTR)data;
    if (!g_going)
        return 0;
    if (!WorkerIdle())
    {
        Later(Hands, data);
        return 0;
    }
    __try
    {
        BYTE *who = Who(of, id), *r = who ? PTRAT(who, 0x10A0) : NULL;
        DWORD want[4], second[4], has[2];
        if (!r || (U32AT(who, 0xDF4) & 0x800) || Held(who, has))
            return 0;
        memcpy(want, r + 0x64, 16);
        memcpy(second, r + 0x74, 16);
        memcpy(r + 0x74, want, 16);
        U32AT(r, 0x64) = has[0];
        U32AT(r, 0x6C) = has[1];
        ((BYTE * (*)(BYTE *, int))GAME(0x1360F0))(who, 0);
        memcpy(r + 0x64, want, 16);
        memcpy(r + 0x74, second, 16);
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("stores fault hands");
    }
    return 0;
}

/* 1 — another thing is worn, 2 — another is held */
static int PersonGets(BYTE *who, int of, DWORD id, const Row *rows, int n)
{
    BYTE *r = PTRAT(who, 0x10A0);
    int i, bag = 0, worn = 0, looks, holds, k;
    __int64 length;
    DWORD hands[8] = {0};
    for (i = 0; i < n; i++)
        if (rows[i].where == IN_BAG)
            bag++;
        else if (rows[i].where == WORN)
            worn++;
        else if (rows[i].where < HAND + 4)
        {
            hands[(rows[i].where - HAND) * 2] = rows[i].number;
            hands[(rows[i].where - HAND) * 2 + 1] = rows[i].marks;
        }
    /* is it seen on him? */
    looks = worn != (int)U32AT(r, 0x84);
    holds = U32AT(r, 0x64) != hands[0] || U32AT(r, 0x6C) != hands[2];
    for (i = k = 0; i < n && !looks; i++)
        if (rows[i].where == WORN)
            looks |= U32AT(PTRAT(r, 0x88), k++ * 8) != rows[i].number;
    length = bag;
    ((SetLengthFn)GAME(0xB8E0))(r + 0xF8, GAME(0x311F70), 1, &length);
    U32AT(r, 0xF0) = (DWORD)bag;
    for (i = k = 0; i < n; i++)
        if (rows[i].where == IN_BAG)
        {
            Kept *to = (Kept *)PTRAT(r, 0xF8) + k++;
            to->number = rows[i].number;
            to->marks = rows[i].marks;
            to->x = rows[i].x;
            to->y = rows[i].y;
        }
    memcpy(r + 0x64, hands, 32);
    if (holds)
        Later(Hands, WHO(of, id));
    if (!looks)
        return holds ? 2 : 0;
    length = worn + 1;
    ((SetLengthFn)GAME(0xB8E0))(r + 0x88, GAME(0x312030), 1, &length);
    U32AT(r, 0x84) = (DWORD)worn;
    for (i = k = 0; i < n; i++)
        if (rows[i].where == WORN)
        {
            U32AT(PTRAT(r, 0x88), k * 8) = rows[i].number;
            U32AT(PTRAT(r, 0x88), k++ * 8 + 4) = rows[i].marks;
        }
    /* the clothes, as the game puts them on (the first half of FUN_100136540) */
    ((void (*)(BYTE *))GAME(0x112540))(r);
    ((void (*)(BYTE *))GAME(0xF1420))(who);
    if (who == PTRAT(GAME(PLAYER), 0))
        ((void (*)(BYTE *))GAME(0x1216F0))(who);
    return holds ? 3 : 1;
}

/* ------------------------------------------------------------------ the windows */

/* (three places of the game have the list its windows are in: of the bags, of the chests, of those who lie there; it may be one list) */
static BYTE *Window(int i)
{
    static const DWORD Lists[] = {0x499780, 0x499790, 0x4997A0};
    BYTE *seen[3];
    int k, j;
    for (k = 0; k < 3; k++)
    {
        BYTE *of = seen[k] = PTRAT(GAME(Lists[k]), 0);
        for (j = 0; j < k && of; j++)
            if (seen[j] == of)
                of = NULL;
        if (!of)
            continue;
        if (i < (int)U32AT(of, 0xA8))
            return PTRAT(PTRAT(of, 0xB0), i * 8);
        i -= (int)U32AT(of, 0xA8);
    }
    return NULL;
}

#define BAG 0xCE1C2010          /* the window of a character that stands: his figure and his bag */
#define LOOT 0xCE1C2040         /* that of one who lies there */
#define CHEST 0xCE1C2013

/* whose bag it is */
static BYTE *Whose(const BYTE *w)
{
    return U32AT(w, 0xB8) == BAG && w[0x79] ? PTRAT(w, 0xC0) : U32AT(w, 0xB8) == LOOT ? PTRAT(w, 0x160) : NULL;
}

/* the window of a holder that is open now, and the box with its things; NULL — there is none */
static BYTE *Open(int of, DWORD id, const BYTE *who, BYTE **box)
{
    BYTE *w;
    int i;
    for (i = 0; (w = Window(i)) != NULL; i++)
        if (!w[0x11B] && (of == OF_STORE ? U32AT(w, 0xB8) == CHEST && U32AT(w, 0x15C) == id : who && Whose(w) == who))
        {
            *box = PTRAT(w, of == OF_STORE ? 0x180 : 0x168);
            return *box && (*box)[0x21B] ? w : NULL;
        }
    return NULL;
}

/* as the player shuts it (the game writes the bag into the record then). 1 — it was open: the row of windows may be another one now. (It stays in the row till it has faded) */
static int Shut(BYTE *w)
{
    if (w[0x11B])
        return 0;
    (*(void (**)(BYTE *, int))(PTRAT(w, 0) + 0xC8))(w, 0);
    return w[0x11B] || Window(0) == NULL;
}

/* The main thread: a body goes, or is not to be seen into any more: a window with it would read what is no more */
static volatile LONG g_unseen;
static char Unseen(void *data)
{
    int i;
    __try
    {
        BYTE *w;
        for (i = 0; (w = Window(i)) != NULL; i++)
            if (Whose(w) == (BYTE *)data && Shut(w))
                i = -1;
        RolesUnseen((BYTE *)data);
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("stores fault unseen");
    }
    InterlockedIncrement(&g_unseen);
    return 0;
}

LONG StoresUnseen(BYTE *who)
{
    static volatile LONG asked;
    Later(Unseen, who);
    return InterlockedIncrement(&asked);
}

int StoresNotSeen(LONG asked) { return g_unseen - asked >= 0; }

static volatile LONG g_searches = -1;
int StoresSearches(void) { return g_searches; }

static DWORD ShownIn(const BYTE *box, const BYTE *who)
{
    const BYTE *list = PTRAT(box, 0x160);
    int n = (int)U32AT(box, 0x158), i;
    DWORD h = Hash(2166136261u, &n, 4);
    for (i = 0; i < n && i < MOST_ROWS; i++)
    {
        h = Hash(h, list + i * 0x18, 12);
        h = Hash(h, list + i * 0x18 + 0x10, 4);
    }
    if (who)
        h = Hash(Hash(h, PTRAT(who, 0x10A0) + 0x64, 32), PTRAT(PTRAT(who, 0x10A0), 0x88), (size_t)U32AT(PTRAT(who, 0x10A0), 0x84) * 8);
    return h;
}

static int Dragging(void)
{
    BYTE *ui = PTRAT(GAME(UI), 0);
    return ui && (U32AT(ui, 0x70) == 0xFB01 || U32AT(ui, 0x70) == 0xFB02);
}

/* changed: 1 — another thing is worn, 2 — another is held */
static void Refresh(int of, DWORD id, BYTE *who, int changed)
{
    BYTE *box, *w = Open(of, id, who, &box);
    int i;
    if (!w)
        return;
    if (of == OF_STORE)
    {
        for (i = 0; i < (int)U32AT(box, 0x158); i++)
            ((__int64 (*)(BYTE *, BYTE *))GAME(0x1079E0))(PTRAT(GAME(PICTURES), 0), PTRAT(box, 0x160) + i * 0x18 + 0xC);
        ((void (*)(BYTE *, DWORD))GAME(0x10A680))(box, id);
        ((void (*)(BYTE *))PTRAT(PTRAT(box, 0), 0x108))(box);
        ((void (*)(BYTE *))GAME(0x10F950))(box);
    }
    else
    {
        ((void (*)(BYTE *, BYTE *))GAME(0x109CC0))(box, PTRAT(who, 0x10A0) + 0xF0);
        /* what he who lies there wears is in a box of its own; the figure in the other window is a body made for it, dressed by the same record. (What the figure holds is made with it: the window is shut) */
        if (U32AT(w, 0xB8) == LOOT)
            ((void (*)(BYTE *, BYTE *))GAME(0x10AA90))(PTRAT(w, 0x170), PTRAT(who, 0x10A0));
        else if (changed & 2)
            Shut(w);
        else if ((changed & 1) && PTRAT(w, 0x158) && PTRAT(PTRAT(w, 0x158), 0x2E0))
            ((void (*)(BYTE *))GAME(0xF1420))(PTRAT(PTRAT(w, 0x158), 0x2E0));
    }
}

/* ------------------------------------------------------------------ messages: rows, then the records of those things only a save knows */

enum { COMES, GOES, WEARS };    /* what a row says: it is there, it is there no more, it is there and something else is written of it */
typedef struct { DWORD tag, id; WORD rows, records; BYTE of, whole, rest[2]; } Head;    /* tag, id — the name of a chest; else the number of the character; whole — all there is; else what has changed */
typedef struct { BYTE where, gone; DWORD tag, number, marks; short x, y; const BYTE *data; DWORD size, flags; } Told;
#define ROW 18
#define RECORD 16

static BYTE *Pack(int of, DWORD id, int whole, const Row *rows, int n, int *size)
{
    BYTE *out = (BYTE *)malloc(MOST_MESSAGE), *p;
    Head h;
    int i, k;
    if (!out)
        return NULL;
    memset(&h, 0, sizeof h);
    h.id = id;
    if (of == OF_STORE)
        StoreName(id, &h.tag, &h.id);
    h.of = (BYTE)of;
    h.whole = (BYTE)whole;
    h.rows = (WORD)n;
    p = out + sizeof h;
    for (i = 0; i < n; i++, p += ROW)
    {
        DWORD tag, number;
        StoreName(rows[i].number, &tag, &number);
        p[0] = rows[i].where;
        p[1] = rows[i].gone;
        memcpy(p + 2, &tag, 4);
        memcpy(p + 6, &number, 4);
        memcpy(p + 10, &rows[i].marks, 4);
        memcpy(p + 14, &rows[i].x, 2);
        memcpy(p + 16, &rows[i].y, 2);
    }
    for (i = 0; i < n; i++)
    {
        const BYTE *data;
        DWORD number = rows[i].number, bytes, flags, name[2];
        for (k = 0; k < i && rows[k].number != number; k++)
            ;
        if (k < i || !(number & 0xC0000000) || !ItemRead(number, &data, &bytes, &flags) || (p - out) + RECORD + (int)bytes > MOST_MESSAGE)
            continue;
        StoreName(number, &name[0], &name[1]);
        memcpy(p, name, 8);
        memcpy(p + 8, &flags, 4);
        memcpy(p + 12, &bytes, 4);
        memcpy(p + RECORD, data, bytes);
        p += RECORD + bytes;
        h.records++;
    }
    memcpy(out, &h, sizeof h);
    *size = (int)(p - out);
    return out;
}

/* how many rows; -1 — it is not whole. The records are read where they lie in the message */
static int Unpack(const BYTE *data, int size, Head *h, Told *rows)
{
    const BYTE *p = data + sizeof *h, *end = data + size;
    int i, k;
    if (size < (int)sizeof *h)
        return -1;
    memcpy(h, data, sizeof *h);
    if (h->rows > MOST_ROWS || p + h->rows * ROW > end || (h->of != OF_STORE && h->of != OF_CREATURE && h->of != OF_PLAYER) || (h->of == OF_PLAYER && h->id >= MAX_PLAYERS))
        return -1;
    memset(rows, 0, (size_t)h->rows * sizeof *rows);
    for (i = 0; i < h->rows; i++, p += ROW)
    {
        rows[i].where = p[0];
        rows[i].gone = p[1];
        memcpy(&rows[i].tag, p + 2, 4);
        memcpy(&rows[i].number, p + 6, 4);
        memcpy(&rows[i].marks, p + 10, 4);
        memcpy(&rows[i].x, p + 14, 2);
        memcpy(&rows[i].y, p + 16, 2);
        if (rows[i].where >= HAND + 4 || rows[i].gone > WEARS)
            return -1;
    }
    for (k = 0; k < h->records; k++)
    {
        DWORD name[2], flags, bytes;
        if (p + RECORD > end)
            return -1;
        memcpy(name, p, 8);
        memcpy(&flags, p + 8, 4);
        memcpy(&bytes, p + 12, 4);
        p += RECORD;
        if (bytes > 0x4000 || p + bytes > end || !ItemWhole(p, bytes))
            return -1;
        for (i = 0; i < h->rows; i++)
            if (rows[i].tag == name[0] && rows[i].number == name[1])
            {
                rows[i].data = p;
                rows[i].size = bytes;
                rows[i].flags = flags;
            }
        p += bytes;
    }
    return h->rows;
}

/* The number here of a thing another copy tells of, with what is written of it there: the one it has had here since it was told of first, else a new one. The main thread, with the worker idle */
DWORD StoreNumber(DWORD tag, DWORD number, const BYTE *data, DWORD size, DWORD flags)
{
    DWORD here = Here(tag, number), had, was;
    const BYTE *own;
    if (!(number & 0xC0000000) || !data)
        return here;
    if (!here)
    {
        here = ItemAdd(data, size, flags);
        if (here)
            StoreSame(tag, number, here);
    }
    else if (!ItemRead(here, &own, &had, &was) || had != size || memcmp(own, data, size))
        ItemWrite(here, data, size);
    return here;
}

static int Written(DWORD number, const Told *of)
{
    const BYTE *data;
    DWORD size, flags;
    return of->data && (number & 0xC0000000) && ItemRead(number, &data, &size, &flags) && size == of->size && !memcmp(data, of->data, size);
}

/* ------------------------------------------------------------------ who holds what, as everybody knows it */

static Holder *HolderOf(int of, DWORD id, int make)
{
    int i;
    for (i = 0; i < g_holder_count; i++)
        if (g_holders[i].id == id && g_holders[i].of == of)
            return &g_holders[i];
    if (!make || g_holder_count == MOST_HOLDERS)
        return NULL;
    memset(&g_holders[g_holder_count], 0, sizeof *g_holders);
    g_holders[g_holder_count].of = of;
    g_holders[g_holder_count].id = id;
    return &g_holders[g_holder_count++];
}

static int Rows_(int of, DWORD id, BYTE *who, Row *out) { return of == OF_STORE ? StoreRows(id, out) : who ? PersonRows(who, out) : -1; }

static void Known(Holder *h, const Row *rows, int n)
{
    Row *copy = (Row *)malloc((size_t)(n + 1) * sizeof *copy);
    if (!copy)
        return;
    memcpy(copy, rows, (size_t)n * sizeof *copy);
    free(h->rows);
    h->rows = copy;
    h->count = n;
}

/* (where a thing lies in the window is nobody's business: the game itself moves it a little when it writes the window down) */
static int Same(const Row *a, const Row *b) { return a->where == b->where && a->number == b->number && a->marks == b->marks; }

static const char *const Names[] = {"", "player", "body", "", "", "", "", "", "", "chest"};      /* by OF_… */

/* ------------------------------------------------------------------ two hands, one thing */

/* What this player has taken himself a moment ago: out of a chest, off somebody, up from the floor (of — 0, id — the number of the thing in the level). Every word goes by the host, so nobody hears of a thing going who
   was told before that it had gone: when such a word finds the thing gone by this player's own hand, two have taken it at the same moment, each in his own game, and both have it. The one whose place comes first keeps
   it, the other gives it back at once. (SEEN: two guests took one pair of boots, the first put them away again before the slow look — Twice — was through, and there were two pairs) */
typedef struct { int of, looked; DWORD id, number, marks, when; } Taking;
static Taking g_takings[32], g_owed[16];
static unsigned g_taking, g_owing;

void StoresTook(int of, DWORD id, DWORD number, DWORD marks)
{
    Taking t;
    memset(&t, 0, sizeof t);
    t.of = of;
    t.id = id;
    t.number = number;
    t.marks = marks;
    t.when = GetTickCount() | 1;
    EnterCriticalSection(&g_jobs);
    g_takings[g_taking++ % 32] = t;
    LeaveCriticalSection(&g_jobs);
}

/* the main thread: another has taken what is not there any more. number: 0 — whatever it was */
static void BothTook(int from, int of, DWORD id, DWORD number)
{
    int i, found = -1;
    if (from < 0 || from >= WireMe())
        return;
    EnterCriticalSection(&g_jobs);
    for (i = 0; i < 32; i++)
        if (g_takings[i].when && g_takings[i].of == of && g_takings[i].id == id && (!number || g_takings[i].number == number) && Elapsed(GetTickCount(), g_takings[i].when) < 20000)
            found = i;
    if (found >= 0)
    {
        g_owed[g_owing++ % 16] = g_takings[found];
        g_takings[found].when = 0;
    }
    LeaveCriticalSection(&g_jobs);
    if (found < 0)
        return;
    Log("stores %X of %d %X: %d has taken it too, it stays there", g_takings[found].number, of, id, from);
    NetSay("first", WireName(from));
}

static char BothUp(void *data)
{
    BothTook((int)((ULONG_PTR)data >> 16), 0, (DWORD)((ULONG_PTR)data & 0xFFFF), 0);
    return 0;
}

/* the world's thread: another has taken up a thing of the level that has gone from here already */
void StoresBoth(int from, WORD id) { Later(BothUp, (void *)((ULONG_PTR)from << 16 | id)); }

/* what is another here than everybody knows goes round, when it is this player's doing (his window was open), or what this copy counts */
static void Changed(Holder *h, BYTE *who, int tell)
{
    static Row now[MOST_ROWS], change[2 * MOST_ROWS];
    static BYTE taken[MOST_ROWS];
    int n = Rows_(h->of, h->id, who, now), i, k, c = 0, worn = 0;
    DWORD at = GetTickCount();
    if (n < 0)
        return;
    if (!h->rows)
    {
        Known(h, now, n);
        return;
    }
    memset(taken, 0, sizeof taken);
    for (i = 0; i < h->count; i++)
    {
        for (k = 0; k < n && (taken[k] || !Same(&h->rows[i], &now[k])); k++)
            ;
        if (k == n)
        {
            change[c] = h->rows[i];
            change[c++].gone = GOES;
            continue;
        }
        taken[k] = 1;
        /* (a blow leaves its trace on a mail coat, a torch burns down: that is told now and then) */
        if (now[k].sum == h->rows[i].sum)
            continue;
        if (tell && at - h->worn_told > 3000)
        {
            change[c] = now[k];
            change[c++].gone = WEARS;
            worn = 1;
        }
        else
            now[k].sum = h->rows[i].sum;
    }
    for (k = 0; k < n; k++)
        if (!taken[k])
        {
            change[c] = now[k];
            change[c++].gone = COMES;
        }
    if (!c)
        return;
    if (worn)
        h->worn_told = at;
    /* (what is only moved about on him goes and comes in the same words) */
    for (i = 0; i < c && tell && !Mine(h->of, h->id); i++)
        if (change[i].gone == GOES && change[i].where < HAND)
        {
            for (k = 0; k < c && (change[k].gone != COMES || change[k].number != change[i].number); k++)
                ;
            if (k == c)
                StoresTook(h->of, h->id, change[i].number, change[i].marks);
        }
    Known(h, now, n);
    if (tell && c <= MOST_ROWS)
    {
        int size = 0;
        BYTE *m = Pack(h->of, h->id, 0, change, c, &size);
        if (m)
            WireSay(WIRE_ALL, SAY_HOLDS, m, size);
        free(m);
        if (NetTell())
            Log("stores %s %X: %d changes told", Names[h->of], h->id, c);
    }
}

/* the window has a list of its own: it is written into the record when it is another than it was */
static int Keeps(Holder *h, BYTE *who, int always)
{
    BYTE *box, *w = Open(h->of, h->id, who, &box);
    DWORD shown;
    if (!w)
        return 0;
    shown = ShownIn(box, who);
    if (!h->seen)
        h->shown = shown;
    else if (shown != h->shown || always)
    {
        if (h->of == OF_STORE)
            ((void (*)(BYTE *, int))GAME(0x10A3A0))(box, 0);
        else
            ((void (*)(BYTE *, BYTE *))GAME(0x109900))(box, PTRAT(who, 0x10A0) + 0xF0);
        h->shown = shown;
    }
    h->seen = 4;
    return 1;
}

/* 1 — this copy counts what it holds: others may do something with it, but what is there is told by this one */
static int Counted(const Holder *h) { return h->of == OF_PLAYER ? Mine(h->of, h->id) : WireMe() == 0; }

/* Two hands may have taken the same thing at the same moment out of one chest, or off the floor, each in his own game: both have it then. The one whose place comes later gives it back — after he has asked the other
   once more what he holds, for what is told may be on its way still */
static void Twice(const Holder *own, BYTE *me)
{
    static DWORD number, since, asked;
    static Row rows[MOST_ROWS];
    DWORD now = GetTickCount(), found = 0;
    int i, k, j, other = -1, n;
    for (k = 0; k < g_holder_count && !found; k++)
    {
        const Holder *h = &g_holders[k];
        if (h->of != OF_PLAYER || h == own || (int)h->id > WireMe() || !h->rows || !Who(h->of, h->id))
            continue;
        for (i = 0; i < own->count && !found; i++)
            for (j = 0; j < h->count && (own->rows[i].number & 0xC0000000) && !found; j++)
                if (h->rows[j].number == own->rows[i].number && (!number || number == h->rows[j].number))
                {
                    found = own->rows[i].number;
                    other = (int)h->id;
                }
    }
    if (!found || found != number)
    {
        number = found;
        since = now;
        asked = 0;
        return;
    }
    if (!asked && now - since > 1000)
    {
        BYTE one = 1;
        asked = now | 1;
        WireSay(other, SAY_HOLDS, &one, 1);
    }
    if (!asked || Elapsed(now, asked) < 2500 || !WorkerIdle() || Dragging())
        return;
    n = PersonRows(me, rows);
    for (i = j = 0; i < n; i++)
        if (rows[i].number != number)
            rows[j++] = rows[i];
    if (n > 0 && j < n)
    {
        Log("stores %X is with %d too: it stays there", number, other);
        Refresh(OF_PLAYER, (DWORD)WireMe(), me, PersonGets(me, OF_PLAYER, (DWORD)WireMe(), rows, j));
    }
    number = 0;
}

/* What this player has to give back is looked for among his things. (It may hang on the mouse still: then as soon as he has let it go; it may have gone on to somebody else: then it is not his to give) */
static void GivesBack(BYTE *me)
{
    static Row rows[MOST_ROWS];
    int k, i, j, n, best, most;
    if (Dragging() || !WorkerIdle())
        return;
    for (k = 0; k < 16; k++)
    {
        Taking *o = &g_owed[k];
        Holder *own = o->when ? HolderOf(OF_PLAYER, (DWORD)WireMe(), 1) : NULL;
        int one = !(o->number & 0xC0000000);
        if (!own)
            continue;
        Keeps(own, me, 1);
        n = PersonRows(me, rows);
        for (i = 0, best = -1, most = 0; i < n; i++)
        {
            int good = rows[i].number != o->number || (one && rows[i].where >= HAND) ? 0 : 1 + (rows[i].where == IN_BAG) * 2 + (rows[i].marks == o->marks) * 4;
            if (good > most)
            {
                most = good;
                best = i;
            }
        }
        if (best < 0)
        {
            if (++o->looked > 6)
                o->when = 0;
            continue;
        }
        for (i = j = 0; i < n; i++)
            if (one ? i != best : rows[i].number != o->number)
                rows[j++] = rows[i];
        o->when = 0;
        Log("stores %X given back", o->number);
        Refresh(OF_PLAYER, (DWORD)WireMe(), me, PersonGets(me, OF_PLAYER, (DWORD)WireMe(), rows, j));
    }
}

/* every frame a few of the holders: the windows that are open or have just been closed four times a second, and what this copy counts once a second — its own player as often as a window */
static char Look(void *data)
{
    static unsigned turn;
    int i;
    if (!g_going || (LONG)(LONG_PTR)data != g_turn)
        return 0;
    turn++;
    __try
    {
        BYTE *w, *me = NetMine();
        if (turn % 6 == 0)
        {
            LONG searches = -1;
            for (i = 0; (w = Window(i)) != NULL; i++)
            {
                DWORD id = 0;
                BYTE *who = U32AT(w, 0xB8) == LOOT && !w[0x11B] ? Whose(w) : NULL;
                if (who && NetAny(who, &id) == OF_PLAYER && id != (DWORD)WireMe())
                    searches = (LONG)id;
            }
            g_searches = searches;
        }
        if (turn % 15 == 0 && !Dragging())
        {
            for (i = 0; (w = Window(i)) != NULL; i++)
            {
                DWORD id = 0;
                BYTE *who = Whose(w);
                int of = who ? NetAny(who, &id) : 0;
                if (U32AT(w, 0xB8) == CHEST && U32AT(w, 0x15C))
                    HolderOf(OF_STORE, U32AT(w, 0x15C), 1);
                else if (of)
                    HolderOf(of, id, 1);
                /* (whoever has come to himself is not searched any more) */
                if (of == OF_PLAYER && U32AT(w, 0xB8) == LOOT && !(U32AT(who, 0xDF4) & 0x800) && Shut(w))
                    i = -1;
            }
            if (me && WireMe() >= 0)
                HolderOf(OF_PLAYER, (DWORD)WireMe(), 1);
        }
        for (i = 0; i < g_holder_count; i++)
        {
            Holder *h = &g_holders[i];
            BYTE *who;
            int own = Mine(h->of, h->id);
            if ((turn + i) % (h->seen || own ? 15 : 60) && h->rows)
                continue;
            who = Who(h->of, h->id);
            if (h->of != OF_STORE && !who)
                continue;
            if (!h->rows)
                Changed(h, who, 0);
            if (Dragging())
                continue;
            if (h->seen)
                h->seen--;
            Keeps(h, who, 0);
            if (h->seen || Counted(h))
                Changed(h, who, 1);
            /* one who lay while his hands were told of */
            if (h->of != OF_STORE && !Counted(h))
            {
                if (h->lay && !(U32AT(who, 0xDF4) & 0x800))
                    Later(Hands, WHO(h->of, h->id));
                h->lay = (U32AT(who, 0xDF4) & 0x800) != 0;
            }
        }
        if (turn % 15 == 3 && me && WireMe() > 0)
            GivesBack(me);
        if (turn % 30 == 7 && me && WireMe() > 0)
        {
            const Holder *own = HolderOf(OF_PLAYER, (DWORD)WireMe(), 0);
            if (own && own->rows)
                Twice(own, me);
        }
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("stores fault look");
    }
    Later(Look, data);
    return 0;
}

/* ------------------------------------------------------------------ from the wire */

/* the words are gone through one after another, as they have come: what is put somewhere and taken away again at once may not come in the other order */
typedef struct Came { struct Came *next; LONG visit; int from, tries, size; BYTE data[1]; } Came;
static Came *g_came, **g_came_last = &g_came;
static volatile LONG g_draining, g_visit;

/* all of it: which of the things that are here is which of those told of. One nobody has told of by its name yet may be here already, with the same written of it (the body was made after the other's look, or the two
   stories have the same chest) */
static int Whole(const Told *rows, int n, const Row *had, int count, Row *out)
{
    static BYTE used[2 * MOST_ROWS];
    int i, k, all = 0;
    memset(used, 0, sizeof used);
    for (i = 0; i < n; i++)
    {
        DWORD here = Here(rows[i].tag, rows[i].number);
        for (k = 0; k < count && here && (used[k] || had[k].number != here); k++)
            ;
        if (!here && rows[i].data)
        {
            for (k = 0; k < count && (used[k] || !Written(had[k].number, &rows[i])); k++)
                ;
            if (k < count)
                StoreSame(rows[i].tag, rows[i].number, had[k].number);
        }
        if (k < count)
            used[k] = 1;
    }
    for (i = 0; i < n; i++)
    {
        DWORD here = StoreNumber(rows[i].tag, rows[i].number, rows[i].data, rows[i].size, rows[i].flags);
        if (!here)
            continue;           /* nobody has told what it is */
        out[all].where = rows[i].where;
        out[all].gone = 0;
        out[all].number = here;
        out[all].marks = rows[i].marks;
        out[all].sum = 0;
        out[all].x = rows[i].x;
        out[all++].y = rows[i].y;
    }
    return all;
}

/* the same words tell that it is in his bag, or on him: it has only been moved there */
static int Stays(const Told *rows, int n, const Told *of)
{
    int i;
    for (i = 0; i < n; i++)
        if (rows[i].gone != GOES && rows[i].where < HAND && rows[i].number == of->number && rows[i].tag == of->tag)
            return 1;
    return 0;
}

static int Out(Row *now, int had, int k)
{
    memmove(&now[k], &now[k + 1], (size_t)(had - k - 1) * sizeof *now);
    return had - 1;
}

/* What has changed; how many there are now. come, went — so many have been put there, taken. What he holds is in the list of his bag as well, with a mark that it is not to be seen there. A thing with a number of its
   own is in his bag or on him, and if two have moved it at the same moment, it is where the last of them has put it. (SEEN: a companion took up a tool, and the others had it in his hand alone: his window did not show it) */
static int Change(const Told *rows, int n, Row *now, int had, int *come, int *went, const Head *of, int from)
{
    int i, k;
    for (i = 0; i < n; i++)
    {
        const Told *r = &rows[i];
        DWORD here = r->gone == GOES ? Here(r->tag, r->number) : StoreNumber(r->tag, r->number, r->data, r->size, r->flags);
        int own = (r->number & 0xC0000000) != 0, hand = r->where >= HAND, best = -1, most = 0;
        if (r->gone == WEARS)
            continue;
        if (own && here && !hand && r->gone == GOES && !Stays(rows, n, r))
        {
            /* it leaves him, wherever he has it by now */
            for (k = had; k-- > 0;)
                if (now[k].number == here)
                {
                    *went += now[k].where < HAND;
                    had = Out(now, had, k);
                    most = 1;
                }
            if (!most)
                BothTook(from, of->of, of->id, here);
            continue;
        }
        for (k = 0; k < had; k++)
        {
            int good = 0;
            if (own && here)
                good = now[k].number == here && (now[k].where == r->where || (!hand && now[k].where < HAND));
            else if (own ? r->gone == GOES && Written(now[k].number, r) : r->gone == GOES && now[k].number == here)
                good = now[k].where == r->where;
            if (good)
                good += (now[k].where == r->where) * 4 + (now[k].marks == r->marks) * 2 + (now[k].x == r->x && now[k].y == r->y);
            if (good > most)
            {
                most = good;
                best = k;
            }
        }
        if (r->gone == GOES)
        {
            if (best < 0)
            {
                if (here && !hand)
                    BothTook(from, of->of, of->id, here);
                continue;
            }
            had = Out(now, had, best);
            *went += !hand;
            continue;
        }
        if (!here || (best < 0 && had == 2 * MOST_ROWS))
            continue;
        if (best < 0)
        {
            best = had++;
            *come += !hand;
        }
        now[best].where = r->where;
        now[best].gone = 0;
        now[best].number = here;
        now[best].marks = r->marks;
        now[best].sum = 0;
        now[best].x = r->x;
        now[best].y = r->y;
    }
    return had;
}

static void Gets(const Came *a)
{
    static Told rows[MOST_ROWS];
    static Row had[2 * MOST_ROWS], now[2 * MOST_ROWS];
    Head h;
    Holder *holder;
    BYTE *who = NULL, *box;
    int n = Unpack(a->data, a->size, &h, rows), count, come = 0, went = 0, changed = 0;
    if (n < 0)
        return;
    if (h.of == OF_STORE && (h.id = Here(h.tag, h.id)) == 0)
        return;                 /* of another level of the host's story */
    /* (all that a player holds he himself tells, all that the others hold the host) */
    if (h.whole && (h.of == OF_PLAYER ? (int)h.id != a->from : a->from != 0))
        return;
    if (h.of != OF_STORE && (who = Who(h.of, h.id)) == NULL)
        return;
    holder = HolderOf(h.of, h.id, 1);
    if (!holder)
        return;
    /* first what this player has done meanwhile */
    if (holder->rows && (Keeps(holder, who, 1) | Counted(holder)))
        Changed(holder, who, 1);
    count = Rows_(h.of, h.id, who, had);
    if (count < 0)
        return;
    memcpy(now, had, (size_t)count * sizeof *now);
    count = h.whole ? Whole(rows, n, had, count, now) : Change(rows, n, now, count, &come, &went, &h, a->from);
    if (count <= MOST_ROWS)
    {
        if (h.of == OF_STORE)
            StoreGets(h.id, now, count);
        else
            changed = PersonGets(who, h.of, h.id, now, count);
        count = Rows_(h.of, h.id, who, now);
        if (count >= 0)
            Known(holder, now, count);
        Refresh(h.of, h.id, who, changed);
        if (Open(h.of, h.id, who, &box))
            holder->shown = ShownIn(box, who);
        if (Mine(h.of, h.id) && come != went)
            NetGiven(a->from, come > went);
    }
    if (WireMe() > 0 && (who = NetMine()) != NULL)
        GivesBack(who);
    if (NetTell() > 1 || (NetTell() && !h.whole))
        Log("stores %s %X of %d: %s %d, now %d", Names[h.of], h.id, a->from, h.whole ? "all" : "changes", n, count);
}

static char Drain(void *data)
{
    LARGE_INTEGER began, now, second;
    QueryPerformanceFrequency(&second);
    QueryPerformanceCounter(&began);
    for (;;)
    {
        Came *a;
        int old;
        EnterCriticalSection(&g_jobs);
        a = g_came;
        if (!a)
            g_draining = 0;
        LeaveCriticalSection(&g_jobs);
        if (!a)
            return 0;
        old = a->visit != g_visit;
        QueryPerformanceCounter(&now);
        /* (a thing on its way under the mouse is left alone: a little later) */
        if (!old && (!g_going || !WorkerFree() || (Dragging() && !LevelGoes() && a->tries++ < 1000) || (now.QuadPart - began.QuadPart) * 1000 > second.QuadPart * 4))
        {
            Later(Drain, data);
            return 0;
        }
        EnterCriticalSection(&g_jobs);
        g_came = a->next;
        if (!g_came)
            g_came_last = &g_came;
        LeaveCriticalSection(&g_jobs);
        if (!old)
            __try
            {
                Gets(a);
            }
            __except (EXCEPTION_EXECUTE_HANDLER)
            {
                Log("stores fault gets");
            }
        free(a);
    }
}

/* the world's thread. Four bytes: a guest has made a character here he knew nothing of, and asks what he holds; one: somebody has made the body of this player, and asks the same */
void StoresHeard(int from, const BYTE *data, int size)
{
    Came *a = g_on && size > 4 && size <= MOST_MESSAGE ? (Came *)malloc(sizeof *a + size) : NULL;
    int begin;
    if (size == 4 && WireMe() == 0)
        StoresTell(from, NULL, *(const DWORD *)data);
    if (size == 1)
        StoresTell(from, NULL, 0);
    if (!a)
        return;
    a->next = NULL;
    a->visit = g_visit;
    a->from = from;
    a->tries = 0;
    a->size = size;
    memcpy(a->data, data, size);
    EnterCriticalSection(&g_jobs);
    *g_came_last = a;
    g_came_last = &a->next;
    begin = !g_draining;
    g_draining = 1;
    LeaveCriticalSection(&g_jobs);
    if (begin)
        Later(Drain, NULL);
}

/* ------------------------------------------------------------------ whoever comes is told of all */

typedef struct { int to, chests, mine, count; DWORD ids[1]; } All;

static int TellOne(int to, int of, DWORD id, const Row *rows, int n)
{
    int size = 0;
    BYTE *m = n >= 0 ? Pack(of, id, 1, rows, n, &size) : NULL;
    if (m)
        WireSay(to, SAY_HOLDS, m, size);
    free(m);
    return m != NULL;
}

static char TellAll(void *data)
{
    static Row rows[MOST_ROWS];
    All *a = (All *)data;
    int chests = 0, people = 0, i;
    __try
    {
        BYTE *base = Base(), *who;
        int count = g_going && a->chests ? (int)U32AT(base, 8) : 0;
        for (i = 0; i < count; i++)
        {
            DWORD id = U32AT(PTRAT(base, 0x10), (size_t)i * 16) | U32AT(base, 0x30);
            chests += TellOne(a->to, OF_STORE, id, rows, StoreRows(id, rows));
        }
        for (i = 0; i < a->count && g_going; i++)
        {
            who = Who(OF_CREATURE, a->ids[i]);
            if (!who || !TellOne(a->to, OF_CREATURE, a->ids[i], rows, PersonRows(who, rows)))
                continue;
            HolderOf(OF_CREATURE, a->ids[i], 1);
            people++;
        }
        /* (what has changed since the others were told last goes to all of them first: whoever is told now is told of it as it is) */
        if (a->mine && g_going && (who = NetMine()) != NULL)
        {
            Holder *own = HolderOf(OF_PLAYER, (DWORD)WireMe(), 1);
            if (own)
                Changed(own, who, 1);
            people += TellOne(a->to, OF_PLAYER, (DWORD)WireMe(), rows, PersonRows(who, rows));
        }
        if (NetTell())
            Log("stores told to %d: %d chests, %d people", a->to, chests, people);
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("stores fault all");
    }
    free(a);
    return 0;
}

/* the world's thread: one — only this character's; 0 without a level — what this player himself holds */
void StoresTell(int to, BYTE *scene, DWORD one)
{
    static BYTE *all[1000];
    int n = !scene ? 1 : Everybody(scene, all, 1000), i;
    All *a = g_going ? (All *)malloc(sizeof *a + (size_t)n * 4) : NULL;
    if (!a)
        return;
    a->to = to;
    a->chests = scene != NULL;
    a->mine = !scene && !one;
    a->count = 0;
    if (one)
        a->ids[a->count++] = one;
    for (i = 0; i < n && scene; i++)
    {
        DWORD id;
        if (NetNumber(all[i], &id) == OF_CREATURE)
            a->ids[a->count++] = id;
    }
    Later(TellAll, a);
}

static char Clear(void *data)
{
    int i;
    for (i = 0; i < g_holder_count; i++)
        free(g_holders[i].rows);
    g_holder_count = 0;
    memset(g_takings, 0, sizeof g_takings);
    memset(g_owed, 0, sizeof g_owed);
    g_level = (BYTE *)data;
    if (g_level && g_on)
    {
        WorkerWatch();
        InterlockedExchange(&g_going, 1);
        Later(Look, (void *)(LONG_PTR)InterlockedIncrement(&g_turn));
    }
    return 0;
}

/* the world's thread: another level, whose things are this copy's or told of from now on; NULL — none */
void StoresLevel(BYTE *scene)
{
    if (!g_on || (!scene && !g_going))
        return;
    InterlockedExchange(&g_going, 0);
    InterlockedIncrement(&g_visit);
    EnterCriticalSection(&g_names_lock);
    g_name_count = 0;
    g_name_free = -1;
    memset(g_by_name, -1, sizeof g_by_name);
    memset(g_by_here, -1, sizeof g_by_here);
    g_tag = Fresh();
    LeaveCriticalSection(&g_names_lock);
    Later(Clear, scene);
}

int StoresBegin(BYTE *image)
{
    if (!PlacesRight(image, Places, sizeof Places / sizeof Places[0], "stores"))
        return 0;
    g_holders = (Holder *)calloc(MOST_HOLDERS, sizeof *g_holders);
    InitializeCriticalSection(&g_names_lock);
    memset(g_by_name, -1, sizeof g_by_name);
    memset(g_by_here, -1, sizeof g_by_here);
    g_tag = Fresh();
    g_item_gone = (ItemGoneFn)Detour(0x102520, 8, (void *)OnItemGone);
    if (!g_item_gone)
    {
        Log("stores off places");
        return 0;
    }
    g_on = g_holders != NULL;
    if (g_on)
        Log("stores on");
    return g_on;
}
