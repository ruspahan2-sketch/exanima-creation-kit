/*
 * What chests and people hold, in a game together (spec §16): what one takes out of a chest or off somebody who lies there is gone for everybody, what is put in is there for everybody.
 *
 * The game rolls what is in a chest while it loads the level, every copy its own: a guest is told by the host what is in each. Later only the changes go round — this is gone, this has
 * come — so that two hands in one chest do not put back what the other has taken.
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
};

typedef struct { DWORD number, marks; short x, y; } Kept;   /* as the game keeps them */
typedef struct { BYTE where, gone; DWORD number, marks; short x, y; } Row;

typedef struct
{
    int of;                     /* OF_STORE, OF_CREATURE; 0 — free */
    DWORD id;                   /* the number of the chest's record; of the character */
    int count, seen;            /* seen — its window was open so many looks ago; 0 — it was not */
    DWORD shown;                /* what the window had */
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

int WorkerIdle(void)
{
    static const DWORD Queues[] = {0x5B3A60, 0x5B39C0, 0x5B3A00};
    int i;
    for (i = 0; i < 3; i++)
        if (*(volatile int *)GAME(Queues[i]) != *(volatile int *)GAME(Queues[i] + 4))
            return 0;
    return !g_sewn;
}

/* 1 — an object may leave the scene: the worker has nothing to do, and the thread that finds how the light falls (0x56B2C0; +0x58: 2 — it waits; +0x48 — how many objects it goes through)
   does not go through them (SEEN: it read an object that was no more). For the main thread, which gives both their work */
int LeavesNow(void)
{
    BYTE *light = PTRAT(GAME(0x56B2C0), 0);
    return WorkerIdle() && (!light || ((U32AT(light, 0x58) & 2) && !U32AT(light, 0x48)));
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
        out[i].number = k.number;
        out[i].marks = k.marks;
        out[i].x = k.x;
        out[i].y = k.y;
    }
    return n;
}

static void StoreGets(DWORD id, const Row *rows, int n)
{
    struct { const BYTE *data; DWORD size, room, flags, rest; } blob;
    const BYTE *data;
    BYTE *fresh;
    DWORD size, flags, at, length, now = 32 + (DWORD)n * 12;
    int entry, i;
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
    entry = ((int (*)(BYTE *, DWORD))GAME(0x104660))(Base(), id & 0x3FFFFFFF);
    memset(&blob, 0, sizeof blob);
    blob.data = fresh;
    blob.size = blob.room = size - length + now;
    blob.flags = 0x38;
    if (entry >= 0)
        ((void (*)(BYTE *, DWORD, void *))GAME(0x1048E0))(Base(), entry, &blob);
    free(fresh);
}

/* ------------------------------------------------------------------ the record of a character */

static BYTE *Who(int of, DWORD id)
{
    BYTE *who = of == OF_CREATURE ? NetBody(0, OF_CREATURE, id) : NULL;
    return who ? who : of == OF_CREATURE && g_level ? PersonById(g_level, id) : NULL;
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
    return n;
}

typedef void (*SetLengthFn)(void *list, const void *what, __int64 dimensions, __int64 *length);

/* what is in his hands becomes what his record says, as the game does it (the second half of FUN_100136540): one who lies without feeling keeps what is there */
static char Hands(void *data)
{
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
        BYTE *who = Who(OF_CREATURE, id), *r = who ? PTRAT(who, 0x10A0) : NULL;
        DWORD want[4], second[4], has[2] = {0};
        int i;
        if (!r || (U32AT(who, 0xDF4) & 0x800))
            return 0;
        for (i = 0; i < 2; i++)
            if (PTRAT(who, 0xE88 + i * 8) && (!i || PTRAT(who, 0xE90) != PTRAT(who, 0xE88)))
                has[i] = U32AT(PTRAT(PTRAT(who, 0xE88 + i * 8), 0x18), 0x180);
        memcpy(want, r + 0x64, 16);
        memcpy(second, r + 0x74, 16);
        if (want[0] == has[0] && want[2] == has[1])
            return 0;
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

static void PersonGets(BYTE *who, DWORD id, const Row *rows, int n)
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
        Later(Hands, (void *)(ULONG_PTR)id);
    if (!looks)
        return;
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
}

/* ------------------------------------------------------------------ the windows */

static BYTE *Window(DWORD list, int i)
{
    BYTE *of = PTRAT(GAME(list), 0);
    return of && i < (int)U32AT(of, 0xA8) ? PTRAT(PTRAT(of, 0xB0), i * 8) : NULL;
}

/* whose bag it is: the window of a character (0xCE1C2010), of one who lies there (0xCE1C2040) */
static BYTE *Whose(const BYTE *w)
{
    return U32AT(w, 0xB8) == 0xCE1C2010 && w[0x79] ? PTRAT(w, 0xC0) : U32AT(w, 0xB8) == 0xCE1C2040 ? PTRAT(w, 0x160) : NULL;
}

/* the window of a holder that is open now, and the box with its things; NULL — there is none */
static BYTE *Open(int of, DWORD id, const BYTE *who, BYTE **box)
{
    BYTE *w;
    int i;
    for (i = 0; (w = Window(of == OF_STORE ? STORES : FIGURES, i)) != NULL; i++)
        if (of == OF_STORE ? U32AT(w, 0xB8) == 0xCE1C2013 && U32AT(w, 0x15C) == id : who && Whose(w) == who)
        {
            *box = PTRAT(w, of == OF_STORE ? 0x180 : 0x168);
            return *box && (*box)[0x21B] ? w : NULL;
        }
    return NULL;
}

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

static void Refresh(int of, DWORD id, BYTE *who)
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
        /* what he who lies there wears is in a box of its own */
        if (U32AT(w, 0xB8) == 0xCE1C2040)
            ((void (*)(BYTE *, BYTE *))GAME(0x10AA90))(PTRAT(w, 0x170), PTRAT(who, 0x10A0));
    }
}

/* ------------------------------------------------------------------ messages: rows, then the records of those things only a save knows */

typedef struct { DWORD id; WORD rows, records; BYTE of, whole, rest[2]; } Head;     /* whole — all there is; else what has changed */
#define ROW 14

static BYTE *Pack(int of, DWORD id, int whole, const Row *rows, int n, int *size)
{
    BYTE *out = (BYTE *)malloc(MOST_MESSAGE), *p;
    Head h;
    int i, k;
    if (!out)
        return NULL;
    memset(&h, 0, sizeof h);
    h.id = id;
    h.of = (BYTE)of;
    h.whole = (BYTE)whole;
    h.rows = (WORD)n;
    p = out + sizeof h;
    for (i = 0; i < n; i++, p += ROW)
    {
        p[0] = rows[i].where;
        p[1] = rows[i].gone;
        memcpy(p + 2, &rows[i].number, 4);
        memcpy(p + 6, &rows[i].marks, 4);
        memcpy(p + 10, &rows[i].x, 2);
        memcpy(p + 12, &rows[i].y, 2);
    }
    for (i = 0; i < n; i++)
    {
        const BYTE *data;
        DWORD number = rows[i].number, bytes, flags;
        for (k = 0; k < i && rows[k].number != number; k++)
            ;
        if (k < i || !(number & 0xC0000000) || !ItemRead(number, &data, &bytes, &flags) || (p - out) + 12 + (int)bytes > MOST_MESSAGE)
            continue;
        memcpy(p, &number, 4);
        memcpy(p + 4, &flags, 4);
        memcpy(p + 8, &bytes, 4);
        memcpy(p + 12, data, bytes);
        p += 12 + bytes;
        h.records++;
    }
    memcpy(out, &h, sizeof h);
    *size = (int)(p - out);
    return out;
}

/* the number of a record with the same content among those of this copy: first the one with that number, then any; else it is put there */
DWORD StoreNumber(DWORD number, const BYTE *data, DWORD size, DWORD flags)
{
    const BYTE *own;
    DWORD own_size, own_flags;
    BYTE *base = Base();
    int n = (int)U32AT(base, 8), i;
    if ((number & 0x80000000) && ItemRead(number, &own, &own_size, &own_flags) && own_size == size && !memcmp(own, data, size) && !NetOwns(number))
        return number;
    for (i = 0; i < n; i++)
    {
        BYTE *entry = PTRAT(base, 0x10) + (size_t)i * 16;
        if (U32AT(entry, 0xC) == size && !memcmp(PTRAT(base, 0x18) + U32AT(entry, 8), data, size) && !NetOwns(U32AT(entry, 0) | U32AT(base, 0x30)))
            return U32AT(entry, 0) | U32AT(base, 0x30);
    }
    return ItemAdd(data, size, flags);
}

/* the other way: the numbers become this copy's. How many rows; -1 — it is not whole */
static int Unpack(const BYTE *data, int size, Head *h, Row *rows)
{
    const BYTE *p = data + sizeof *h, *end = data + size;
    int i, k;
    if (size < (int)sizeof *h)
        return -1;
    memcpy(h, data, sizeof *h);
    if (h->rows > MOST_ROWS || p + h->rows * ROW > end || (h->of != OF_STORE && h->of != OF_CREATURE))
        return -1;
    for (i = 0; i < h->rows; i++, p += ROW)
    {
        rows[i].where = p[0];
        rows[i].gone = p[1];
        memcpy(&rows[i].number, p + 2, 4);
        memcpy(&rows[i].marks, p + 6, 4);
        memcpy(&rows[i].x, p + 10, 2);
        memcpy(&rows[i].y, p + 12, 2);
        if (rows[i].where >= HAND + 4)
            return -1;
    }
    for (k = 0; k < h->records; k++)
    {
        DWORD number, flags, bytes, here;
        if (p + 12 > end)
            return -1;
        memcpy(&number, p, 4);
        memcpy(&flags, p + 4, 4);
        memcpy(&bytes, p + 8, 4);
        p += 12;
        if (bytes > 0x4000 || p + bytes > end || !ItemWhole(p, bytes))
            return -1;
        here = StoreNumber(number, p, bytes, flags);
        p += bytes;
        for (i = 0; i < h->rows; i++)
            if (rows[i].number == number && rows[i].gone < 2)
            {
                rows[i].number = here;
                rows[i].gone |= 2;      /* (so that a number put in is not taken for one still to be changed) */
            }
    }
    for (i = 0; i < h->rows; i++)
    {
        if ((rows[i].number & 0xC0000000) && !(rows[i].gone & 2))
            rows[i].number = 0;         /* nobody has told what it is */
        rows[i].gone &= 1;
    }
    return h->rows;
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

/* what is another here than everybody knows goes round, when it is this player's doing (his window was open), or the host's */
static void Changed(Holder *h, BYTE *who, int tell)
{
    static Row now[MOST_ROWS], change[2 * MOST_ROWS];
    static BYTE taken[MOST_ROWS];
    int n = Rows_(h->of, h->id, who, now), i, k, c = 0;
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
        if (k < n)
            taken[k] = 1;
        else
        {
            change[c] = h->rows[i];
            change[c++].gone = 1;
        }
    }
    for (k = 0; k < n; k++)
        if (!taken[k])
        {
            change[c] = now[k];
            change[c++].gone = 0;
        }
    if (!c)
        return;
    Known(h, now, n);
    if (tell && c <= MOST_ROWS)
    {
        int size = 0;
        BYTE *m = Pack(h->of, h->id, 0, change, c, &size);
        if (m)
            WireSay(WIRE_ALL, SAY_HOLDS, m, size);
        free(m);
        if (NetTell())
            Log("stores %s %X: %d changes told", h->of == OF_STORE ? "chest" : "body", h->id, c);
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

/* four times a second: the windows that are open, or have just been closed, and — the host — everybody and everything */
static char Look(void *data)
{
    static int turn;
    int i;
    if (!g_going || (LONG)(LONG_PTR)data != g_turn)
        return 0;
    if (++turn % 15 == 0)
        __try
        {
            BYTE *w;
            if (!Dragging())
            {
                for (i = 0; (w = Window(STORES, i)) != NULL; i++)
                    if (U32AT(w, 0xB8) == 0xCE1C2013 && U32AT(w, 0x15C))
                        HolderOf(OF_STORE, U32AT(w, 0x15C), 1);
                for (i = 0; (w = Window(FIGURES, i)) != NULL; i++)
                {
                    DWORD id;
                    BYTE *who = Whose(w);
                    if (who && NetAny(who, &id) == OF_CREATURE)
                        HolderOf(OF_CREATURE, id, 1);
                }
            }
            for (i = 0; i < g_holder_count; i++)
            {
                Holder *h = &g_holders[i];
                BYTE *who = NULL;
                if (h->of == OF_CREATURE && (who = Who(h->of, h->id)) == NULL)
                    continue;
                if (!h->rows)
                    Changed(h, who, 0);
                if (Dragging())
                    continue;
                if (h->seen)
                    h->seen--;
                Keeps(h, who, 0);
                if (h->seen || turn % 60 == 0)
                    Changed(h, who, h->seen || WireMe() == 0);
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

typedef struct { int from, tries, size; BYTE data[1]; } Came;

static int Alike(DWORD a, DWORD b)
{
    const BYTE *x, *y;
    DWORD n, m, f;
    return a == b || ((a & 0xC0000000) && (b & 0xC0000000) && ItemRead(a, &x, &n, &f) && ItemRead(b, &y, &m, &f) && n == m && !memcmp(x, y, n));
}

static char Gets(void *data)
{
    static Row rows[MOST_ROWS], now[2 * MOST_ROWS];
    Came *a = (Came *)data;
    Head h;
    memset(&h, 0, sizeof h);
    __try
    {
        Holder *holder;
        BYTE *who = NULL;
        int n, had, i, k;
        /* a thing on its way under the mouse is left alone: a little later */
        if (g_going && (!WorkerIdle() || (Dragging() && a->tries++ < 1000)))
        {
            Later(Gets, a);
            return 0;
        }
        n = g_going ? Unpack(a->data, a->size, &h, rows) : -1;
        if (n >= 0 && h.of == OF_CREATURE)
            who = Who(h.of, h.id);
        if (n >= 0 && (who || h.of == OF_STORE))
        {
            holder = HolderOf(h.of, h.id, 1);
            if (holder)
            {
                /* first what this player has done meanwhile */
                if (holder->rows && Keeps(holder, who, 1))
                    Changed(holder, who, 1);
                had = Rows_(h.of, h.id, who, now);
                if (had >= 0)
                {
                    if (h.whole)
                    {
                        memcpy(now, rows, (size_t)n * sizeof *now);
                        had = n;
                    }
                    else
                        for (i = 0; i < n; i++)
                        {
                            int best = -1;
                            if (!rows[i].gone)
                            {
                                if (had < 2 * MOST_ROWS)
                                    now[had++] = rows[i];
                                continue;
                            }
                            for (k = 0; k < had; k++)
                                if (now[k].where == rows[i].where && Alike(now[k].number, rows[i].number) && (best < 0 || (now[k].x == rows[i].x && now[k].y == rows[i].y)))
                                    best = k;
                            if (best >= 0)
                            {
                                memmove(&now[best], &now[best + 1], (size_t)(had - best - 1) * sizeof *now);
                                had--;
                            }
                        }
                    if (had <= MOST_ROWS)
                    {
                        if (h.of == OF_STORE)
                            StoreGets(h.id, now, had);
                        else
                            PersonGets(who, h.id, now, had);
                        had = Rows_(h.of, h.id, who, now);
                        if (had >= 0)
                            Known(holder, now, had);
                        Refresh(h.of, h.id, who);
                        {
                            BYTE *box;
                            if (Open(h.of, h.id, who, &box))
                                holder->shown = ShownIn(box, who);
                        }
                    }
                    if (NetTell() > 1 || (NetTell() && !h.whole))
                        Log("stores %s %X of %d: %s %d, now %d", h.of == OF_STORE ? "chest" : "body", h.id, a->from, h.whole ? "all" : "changes", n, had);
                }
            }
        }
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("stores fault gets");
    }
    free(a);
    return 0;
}

/* the world's thread. Four bytes: a guest has made a character here he knew nothing of, and asks what he holds */
void StoresHeard(int from, const BYTE *data, int size)
{
    Came *a = g_going && size > 4 && size <= MOST_MESSAGE ? (Came *)malloc(sizeof *a + size) : NULL;
    if (size == 4 && WireMe() == 0)
        StoresTell(from, NULL, *(const DWORD *)data);
    if (!a)
        return;
    a->from = from;
    a->tries = 0;
    a->size = size;
    memcpy(a->data, data, size);
    Later(Gets, a);
}

/* ------------------------------------------------------------------ whoever comes is told of all */

typedef struct { int to, chests, count; DWORD ids[1]; } All;

static char TellAll(void *data)
{
    static Row rows[MOST_ROWS];
    All *a = (All *)data;
    int chests = 0, people = 0, i, n, size = 0;
    __try
    {
        BYTE *base = Base();
        int count = g_going && a->chests ? (int)U32AT(base, 8) : 0;
        for (i = 0; i < count; i++)
        {
            BYTE *entry = PTRAT(base, 0x10) + (size_t)i * 16, *m;
            DWORD id = U32AT(entry, 0) | U32AT(base, 0x30);
            n = StoreRows(id, rows);
            m = n >= 0 ? Pack(OF_STORE, id, 1, rows, n, &size) : NULL;
            if (!m)
                continue;
            WireSay(a->to, SAY_HOLDS, m, size);
            free(m);
            chests++;
        }
        for (i = 0; i < a->count && g_going; i++)
        {
            BYTE *who = Who(OF_CREATURE, a->ids[i]), *m;
            n = who ? PersonRows(who, rows) : -1;
            m = n >= 0 ? Pack(OF_CREATURE, a->ids[i], 1, rows, n, &size) : NULL;
            if (!m)
                continue;
            HolderOf(OF_CREATURE, a->ids[i], 1);
            WireSay(a->to, SAY_HOLDS, m, size);
            free(m);
            people++;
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

/* the world's thread: one — only this character's */
void StoresTell(int to, BYTE *scene, DWORD one)
{
    static BYTE *all[1000];
    int n = one ? 1 : People(scene, all, 1000), i;
    All *a = g_going ? (All *)malloc(sizeof *a + (size_t)n * 4) : NULL;
    if (!a)
        return;
    a->to = to;
    a->chests = !one;
    a->count = 0;
    if (one)
        a->ids[a->count++] = one;
    else
        for (i = 0; i < n; i++)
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
    Later(Clear, scene);
}

void StoresBegin(BYTE *image)
{
    if (!PlacesRight(image, Places, sizeof Places / sizeof Places[0], "stores"))
        return;
    g_holders = (Holder *)calloc(MOST_HOLDERS, sizeof *g_holders);
    g_on = g_holders != NULL;
    Log("stores on");
}
