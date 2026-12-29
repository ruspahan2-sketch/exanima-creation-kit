/*
 * The wire of a game together (eck_net.c). One copy is the host: it listens at a port, the others come to it and speak through it. What must come — who he is, a
 * blow, a door — goes by TCP: whole, in order. The snapshots of bodies go by UDP at the same port: a lost one is not asked for again, the next is newer.
 *
 * Everything that comes is somebody else's word: every size is looked at before it is used, who speaks is known by his connection (by the key of his
 * packets), not by what he says of himself.
 *
 * A thread of its own does all of it, so that a paused game still answers.
 */
#define WIN32_LEAN_AND_MEAN
#include <winsock2.h>
#include <ws2tcpip.h>
#include <windows.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include "eck_runtime.h"
#include "eck_wire.h"

#define PROTOCOL 7              /* 7 - 0.9.85: what a lever has set going is told by him who has drawn it (SAY_TURNS) */
#define MOST_MESSAGE (4 << 20)
#define MOST_WAITING (16 << 20)
#define SHOTS 256
#define SILENCE 15000           /* so long without a word he is gone, milliseconds */

enum { HELLO = 1, WELCOME, REFUSED, CAME, GONE, PING, PONG };

typedef struct { DWORD size; BYTE type, from, to, rest; } Head;          /* size — of what comes after it */
typedef struct { DWORD protocol, content; char name[NAME]; } Hello;      /* (after it: what the content is, in words) */
typedef struct { char mark[4]; DWORD protocol; } Seek;                  /* whoever looks for a game asks so at the port */
typedef struct { char mark[4]; DWORD protocol, content; WORD port; BYTE players, most; char name[NAME]; } Here;
typedef struct { DWORD key; BYTE place, most; BYTE rest[2]; char names[MAX_PLAYERS][NAME]; } Welcome;
typedef struct { DWORD key; BYTE kind, from; WORD size; } ShotHead;

typedef struct
{
    int on;                     /* 0 — free, 1 — has come and is not greeted yet, 2 — one of the game */
    SOCKET tcp;
    struct sockaddr_in udp;
    int udp_known;
    DWORD key, heard, asked;
    int trip;
    BYTE *in, *out;
    int in_have, in_room, out_from, out_have, out_room;
} Peer;

static CRITICAL_SECTION g_lock;
static Peer g_peers[MAX_PLAYERS];       /* the host's guests by their places; a guest has the host at 0 */
static struct { int here; char name[NAME]; } g_players[MAX_PLAYERS];
static int g_me = -1, g_host, g_most, g_port;
static DWORD g_content;
static char g_name[NAME], g_to[128], g_about[MOST_ABOUT];
static SOCKET g_listen = INVALID_SOCKET, g_udp = INVALID_SOCKET;
static volatile LONG g_session;         /* another number for every game together: a thread of one that has ended sees it and goes */
static int g_once, g_refused, g_tries, g_made, g_rest;       /* g_rest — somebody has hung up without a word: not at once again */
static Message *g_first, *g_last;
static size_t g_waiting;
static struct { int from, size; BYTE data[SHOT_PACKET]; } *g_shots;
static volatile LONG g_shot_in, g_shot_out;

/* ------------------------------------------------------------------ for the game */

static void (*g_note)(int type, int from, const BYTE *data, int size);
void WireNote(void (*note)(int type, int from, const BYTE *data, int size)) { g_note = note; }

static void Tell(int type, int from, const void *data, int size)
{
    Message *m;
    if (g_note)
        g_note(type, from, (const BYTE *)data, size);
    if (g_waiting + size > MOST_WAITING || (m = (Message *)malloc(sizeof *m + size + 1)) == NULL)
        return;
    m->next = NULL;
    m->type = type;
    m->from = from;
    m->size = size;
    if (size)
        memcpy(m->data, data, size);
    m->data[size] = 0;
    if (g_last)
        g_last->next = m;
    else
        g_first = m;
    g_last = m;
    g_waiting += size;
}

Message *WireHear(void)
{
    Message *m;
    if (!g_first)
        return NULL;
    EnterCriticalSection(&g_lock);
    m = g_first;
    if (m)
    {
        g_first = m->next;
        if (!g_first)
            g_last = NULL;
        g_waiting -= m->size;
    }
    LeaveCriticalSection(&g_lock);
    return m;
}

/* The thread of the world while it does its work before a step: the connection may go meanwhile (in the thread of the wire), but for that thread its place is what it was till it is done. SEEN: a host went in that very
   moment, and one of his guests looked for the roles of the player at the place -1 */
static volatile DWORD g_holds;
static int g_held;

int WireMe(void)
{
    int me = g_me;
    return me < 0 && g_holds && g_holds == GetCurrentThreadId() ? g_held : me;
}

void WireHolds(int on)
{
    if (on)
        g_held = g_me;
    g_holds = on ? GetCurrentThreadId() : 0;
}
void WirePatience(int once) { g_once = once; }

int WireState(int *tries)
{
    if (tries)
        *tries = g_tries;
    return g_udp == INVALID_SOCKET ? WIRE_OFF : g_refused ? WIRE_REFUSED : g_me >= 0 ? WIRE_IN : g_peers[0].on ? WIRE_ASKS : WIRE_GOES;
}

int WireHere(int place) { return place >= 0 && place < MAX_PLAYERS && g_players[place].here; }
const char *WireName(int place) { return place >= 0 && place < MAX_PLAYERS ? g_players[place].name : ""; }

int WireTrip(int place)
{
    Peer *p = &g_peers[g_host ? place : 0];
    return place >= 0 && place < MAX_PLAYERS && p->on == 2 ? p->trip : 0;
}

/* ------------------------------------------------------------------ messages */

static void Quiet(SOCKET s)
{
    u_long yes = 1;
    ioctlsocket(s, FIONBIO, &yes);
}

static int Room(BYTE **at, int *room, int need)
{
    BYTE *more;
    int n = *room ? *room : 0x4000;
    if (need <= *room)
        return 1;
    if (need > MOST_WAITING)
        return 0;
    while (n < need)
        n *= 2;
    if ((more = (BYTE *)realloc(*at, n)) == NULL)
        return 0;
    *at = more;
    *room = n;
    return 1;
}

/* what waits goes as far as the socket takes it; 0 — the connection is no more */
static int Flush(Peer *p)
{
    while (p->out_have > p->out_from)
    {
        int n = send(p->tcp, (char *)p->out + p->out_from, p->out_have - p->out_from, 0);
        if (n < 0)
            return WSAGetLastError() == WSAEWOULDBLOCK;
        p->out_from += n;
    }
    p->out_from = p->out_have = 0;
    return 1;
}

static void Send(Peer *p, int type, int from, int to, const void *data, int size)
{
    Head h;
    if (!p->on || !Room(&p->out, &p->out_room, p->out_have + (int)sizeof h + size))
        return;
    h.size = (DWORD)size;
    h.type = (BYTE)type;
    h.from = (BYTE)from;
    h.to = (BYTE)to;
    h.rest = 0;
    memcpy(p->out + p->out_have, &h, sizeof h);
    if (size)
        memcpy(p->out + p->out_have + sizeof h, data, size);
    p->out_have += (int)sizeof h + size;
    Flush(p);       /* (a broken connection is seen by the thread) */
}

void WireSay(int to, int type, const void *data, int size)
{
    int i;
    if (g_me < 0 || size < 0 || size > MOST_MESSAGE)
        return;
    EnterCriticalSection(&g_lock);
    if (g_host)
    {
        for (i = 1; i < MAX_PLAYERS; i++)
            if (g_peers[i].on == 2 && (to == WIRE_ALL || to == i))
                Send(&g_peers[i], type, 0, i, data, size);
    }
    else
        Send(&g_peers[0], type, g_me, to == WIRE_ALL ? 0xFF : to, data, size);
    LeaveCriticalSection(&g_lock);
}

static void Leaves(int place, const char *why)
{
    Peer *p = &g_peers[place];
    int i, was = p->on;
    if (!was)
        return;
    closesocket(p->tcp);
    free(p->in);
    free(p->out);
    memset(p, 0, sizeof *p);
    Log("wire %d left: %s", place, why);
    if (g_host)
    {
        if (was == 2)
        {
            BYTE who = (BYTE)place;
            g_players[place].here = 0;
            for (i = 1; i < MAX_PLAYERS; i++)
                if (g_peers[i].on == 2)
                    Send(&g_peers[i], GONE, 0, i, &who, 1);
            Tell(NEWS_GONE, place, g_players[place].name, (int)strlen(g_players[place].name));
        }
        return;
    }
    /* (it was no host, or one of another kind) */
    if (was == 1 && !g_refused)
        g_tries++;
    g_rest = 1;
    for (i = 0; i < MAX_PLAYERS; i++)
        g_players[i].here = 0;
    g_me = -1;
    Tell(NEWS_LOST, 0, why, (int)strlen(why));
}

static void Named(char out[NAME], const char *in)
{
    int i;
    for (i = 0; i < NAME - 1 && in[i]; i++)
        out[i] = (unsigned char)in[i] < 32 ? ' ' : in[i];
    out[i] = 0;
    if (!i)
        strcpy_s(out, NAME, "?");
}

static DWORD Key(void)
{
    LARGE_INTEGER t;
    DWORD k;
    QueryPerformanceCounter(&t);
    k = (DWORD)t.QuadPart * 2654435761u ^ GetCurrentProcessId() << 13 ^ (DWORD)(ULONG_PTR)&t;
    return k ? k : 1;
}

/* the word that says why, and what is played here */
static void Refuse(Peer *p, int place, const char *no)
{
    static char text[MOST_ABOUT + 16];
    _snprintf_s(text, sizeof text, _TRUNCATE, "%s\n%s", no, strcmp(no, "content") ? "" : g_about);
    Send(p, REFUSED, 0, place, text, (int)strlen(text));
    Log("wire refused: %s", no);
}

/* 0 — he is to go */
static int Heard(int place, const Head *h, const BYTE *data)
{
    Peer *p = &g_peers[place];
    int i, size = (int)h->size;
    p->heard = GetTickCount();
    if (p->on == 1 && g_host)
    {
        const Hello *hello = (const Hello *)data;
        Welcome w;
        const char *no = NULL;
        /* (the greeting of 0.9.77 and before was as long as this one without its words) */
        if (h->type != HELLO || size < (int)sizeof *hello)
            return 0;
        if (hello->protocol != PROTOCOL)
            no = "version";
        else if (hello->content != g_content)
            no = "content";
        if (no)
        {
            Refuse(p, place, no);
            return 0;
        }
        Named(g_players[place].name, hello->name);
        p->on = 2;
        p->key = Key();
        memset(&w, 0, sizeof w);
        w.key = p->key;
        w.place = (BYTE)place;
        w.most = (BYTE)g_most;
        g_players[place].here = 1;
        for (i = 0; i < MAX_PLAYERS; i++)
            if (g_players[i].here)
                memcpy(w.names[i], g_players[i].name, NAME);
        Send(p, WELCOME, 0, place, &w, sizeof w);
        for (i = 1; i < MAX_PLAYERS; i++)
            if (i != place && g_peers[i].on == 2)
                Send(&g_peers[i], CAME, place, i, g_players[place].name, NAME);
        Tell(NEWS_CAME, place, g_players[place].name, (int)strlen(g_players[place].name));
        Log("wire %d came", place);
        return 1;
    }
    if (h->type == PING)
    {
        if (size == 4)
            Send(p, PONG, g_me, place, data, 4);
        return 1;
    }
    if (h->type == PONG)
    {
        DWORD at;
        if (size == 4)
        {
            memcpy(&at, data, 4);
            at = GetTickCount() - at;
            p->trip = at < 5000 ? (p->trip ? (p->trip * 3 + (int)at) / 4 : (int)at) : p->trip;
        }
        return 1;
    }
    if (g_host)
    {
        if (h->type < WIRE_OWN)
            return 1;
        /* who speaks is known by his connection */
        if (h->to == 0 || h->to == 0xFF)
            Tell(h->type, place, data, size);
        for (i = 1; i < MAX_PLAYERS; i++)
            if (i != place && g_peers[i].on == 2 && (h->to == 0xFF || h->to == i))
                Send(&g_peers[i], h->type, place, i, data, size);
        return 1;
    }
    if (h->type == WELCOME && p->on == 1 && size == sizeof(Welcome))
    {
        const Welcome *w = (const Welcome *)data;
        if (w->place < 1 || w->place >= MAX_PLAYERS)
            return 0;
        p->key = w->key;
        p->on = 2;
        g_me = w->place;
        g_tries = 0;
        for (i = 0; i < MAX_PLAYERS; i++)
            if (w->names[i][0])
            {
                Named(g_players[i].name, w->names[i]);
                g_players[i].here = 1;
            }
        Tell(NEWS_PLACE, g_me, NULL, 0);
        for (i = 0; i < MAX_PLAYERS; i++)
            if (g_players[i].here && i != g_me)
                Tell(NEWS_CAME, i, g_players[i].name, (int)strlen(g_players[i].name));
        Log("wire place %d", g_me);
        return 1;
    }
    if (h->type == REFUSED && p->on == 1)
    {
        g_refused = g_once;
        Tell(NEWS_NO, 0, data, size < MOST_ABOUT ? size : MOST_ABOUT);
        Log("wire refused by the host");
        return 0;
    }
    if (p->on != 2 || h->from >= MAX_PLAYERS || h->from == g_me)
        return 1;
    if (h->type == CAME && size == NAME)
    {
        Named(g_players[h->from].name, (const char *)data);
        g_players[h->from].here = 1;
        Tell(NEWS_CAME, h->from, g_players[h->from].name, (int)strlen(g_players[h->from].name));
    }
    else if (h->type == GONE && size == 1 && data[0] > 0 && data[0] < MAX_PLAYERS && data[0] != g_me)
    {
        g_players[data[0]].here = 0;
        Tell(NEWS_GONE, data[0], g_players[data[0]].name, (int)strlen(g_players[data[0]].name));
    }
    else if (h->type >= WIRE_OWN)
        Tell(h->type, h->from, data, size);
    return 1;
}

/* what has come by TCP; 0 — he is to go */
static int Read(int place)
{
    Peer *p = &g_peers[place];
    for (;;)
    {
        int n, at = 0;
        if (!Room(&p->in, &p->in_room, p->in_have + 0x4000))
            return 0;
        n = recv(p->tcp, (char *)p->in + p->in_have, p->in_room - p->in_have, 0);
        if (n == 0)
            return 0;
        if (n < 0)
            return WSAGetLastError() == WSAEWOULDBLOCK;
        p->in_have += n;
        while (p->in_have - at >= (int)sizeof(Head))
        {
            Head h;
            memcpy(&h, p->in + at, sizeof h);
            /* one who has not been greeted has little to say */
            if (h.size > (DWORD)(p->on == 2 ? MOST_MESSAGE : MOST_ABOUT + 256))
                return 0;
            if (p->in_have - at < (int)(sizeof h + h.size))
                break;
            if (!Heard(place, &h, p->in + at + sizeof h))
                return 0;
            at += (int)(sizeof h + h.size);
        }
        memmove(p->in, p->in + at, p->in_have - at);
        p->in_have -= at;
    }
}

/* ------------------------------------------------------------------ snapshots */

static void ShotIn(int from, const BYTE *data, int size)
{
    LONG at = g_shot_in;
    if (at - g_shot_out >= SHOTS)
        return;                 /* the game stands: the old ones are of no use, and there is no room */
    g_shots[at & (SHOTS - 1)].from = from;
    g_shots[at & (SHOTS - 1)].size = size;
    memcpy(g_shots[at & (SHOTS - 1)].data, data, size);
    InterlockedIncrement(&g_shot_in);
}

int WireShotHear(int *from, BYTE *out, int most)
{
    /* (a game that has just ended may have put the end before the beginning) */
    while (g_shots && g_shot_in - g_shot_out > 0)
    {
        LONG at = g_shot_out;
        int size = g_shots[at & (SHOTS - 1)].size;
        *from = g_shots[at & (SHOTS - 1)].from;
        if (size > 0 && size <= most)
            memcpy(out, g_shots[at & (SHOTS - 1)].data, size);
        InterlockedIncrement(&g_shot_out);
        if (size > 0 && size <= most)
            return size;
    }
    return 0;
}

/* the thread of the wire: those of this player that wait to be heard are worth nothing any more */
void WireShotsOff(int from)
{
    LONG at;
    if (g_shots)
        for (at = g_shot_out; g_shot_in - at > 0; at++)
            if (g_shots[at & (SHOTS - 1)].from == from)
                g_shots[at & (SHOTS - 1)].size = 0;
}

static void ShotOut(Peer *p, int from, const void *data, int size)
{
    BYTE packet[sizeof(ShotHead) + SHOT_PACKET];
    ShotHead h;
    if (p->on != 2 || !p->udp_known)
        return;
    h.key = p->key;
    h.kind = 1;
    h.from = (BYTE)from;
    h.size = (WORD)size;
    memcpy(packet, &h, sizeof h);
    if (size)
        memcpy(packet + sizeof h, data, size);
    sendto(g_udp, (char *)packet, (int)sizeof h + size, 0, (struct sockaddr *)&p->udp, sizeof p->udp);
}

void WireShot(const void *data, int size)
{
    int i;
    if (g_me < 0 || size < 0 || size > SHOT_PACKET)
        return;
    EnterCriticalSection(&g_lock);
    if (g_host)
        for (i = 1; i < MAX_PLAYERS; i++)
            ShotOut(&g_peers[i], 0, data, size);
    else
        ShotOut(&g_peers[0], g_me, data, size);
    LeaveCriticalSection(&g_lock);
}

static void ReadShots(void)
{
    BYTE packet[2048];
    struct sockaddr_in from;
    int n, i, size;
    for (;;)
    {
        ShotHead h;
        int len = sizeof from;
        n = recvfrom(g_udp, (char *)packet, sizeof packet, 0, (struct sockaddr *)&from, &len);
        if (n < 0)
        {
            if (WSAGetLastError() == WSAECONNRESET)
                continue;       /* a word to one who is gone has come back */
            return;
        }
        if (n == sizeof(Seek) && !memcmp(packet, "ECK?", 4))
        {
            Here here;
            if (!g_host)
                continue;
            memset(&here, 0, sizeof here);
            memcpy(here.mark, "ECK!", 4);
            here.protocol = PROTOCOL;
            here.content = g_content;
            here.port = (WORD)g_port;
            here.most = (BYTE)g_most;
            for (i = 0; i < MAX_PLAYERS; i++)
                here.players += (BYTE)(g_players[i].here != 0);
            memcpy(here.name, g_name, NAME);
            sendto(g_udp, (char *)&here, sizeof here, 0, (struct sockaddr *)&from, len);
            continue;
        }
        if (n < (int)sizeof h)
            continue;
        memcpy(&h, packet, sizeof h);
        size = n - (int)sizeof h;
        if (h.kind != 1 || h.size != size || size > SHOT_PACKET)
            continue;
        if (g_host)
        {
            for (i = 1; i < MAX_PLAYERS && !(g_peers[i].on == 2 && g_peers[i].key == h.key); i++)
                ;
            if (i == MAX_PLAYERS)
                continue;
            /* his address is where his packets come from: he may sit behind a router */
            g_peers[i].udp = from;
            g_peers[i].udp_known = 1;
            if (size)
            {
                int k;
                ShotIn(i, packet + sizeof h, size);
                for (k = 1; k < MAX_PLAYERS; k++)
                    if (k != i)
                        ShotOut(&g_peers[k], i, packet + sizeof h, size);
            }
        }
        else if (g_peers[0].on == 2 && h.key == g_peers[0].key && h.from < MAX_PLAYERS && h.from != g_me && size)
            ShotIn(h.from, packet + sizeof h, size);
    }
}

/* ------------------------------------------------------------------ the thread */

static struct { SOCKET s; DWORD since; } g_away[4];     /* those there was no place for */

static void SeeOff(int all)
{
    char bytes[512];
    int i;
    for (i = 0; i < 4; i++)
        if (g_away[i].s && g_away[i].s != INVALID_SOCKET && (all || recv(g_away[i].s, bytes, sizeof bytes, 0) == 0 || GetTickCount() - g_away[i].since > 1500))
        {
            closesocket(g_away[i].s);
            g_away[i].s = INVALID_SOCKET;
        }
}

static void Take(void)
{
    struct sockaddr_in from;
    int len = sizeof from, i, yes = 1;
    SOCKET s = accept(g_listen, (struct sockaddr *)&from, &len);
    if (s == INVALID_SOCKET)
        return;
    for (i = 1; i < g_most && g_peers[i].on; i++)
        ;
    if (i >= g_most)
    {
        Head no = {5, REFUSED, 0, 0, 0};
        char bytes[sizeof no + 5];
        memcpy(bytes, &no, sizeof no);
        memcpy(bytes + sizeof no, "full\n", 5);
        send(s, bytes, sizeof bytes, 0);
        shutdown(s, SD_SEND);
        /* (what he says is read for a moment more: a connection shut with something unread in it takes our word back) */
        Quiet(s);
        for (i = 0; i < 4 && g_away[i].s != INVALID_SOCKET && g_away[i].s; i++)
            ;
        i &= 3;
        if (g_away[i].s && g_away[i].s != INVALID_SOCKET)
            closesocket(g_away[i].s);
        g_away[i].s = s;
        g_away[i].since = GetTickCount();
        Log("wire refused: full");
        return;
    }
    Quiet(s);
    setsockopt(s, IPPROTO_TCP, TCP_NODELAY, (char *)&yes, sizeof yes);
    memset(&g_peers[i], 0, sizeof g_peers[i]);
    g_peers[i].tcp = s;
    g_peers[i].on = 1;
    g_peers[i].heard = GetTickCount();
}

/* a guest goes to the host; 0 — not this time */
static int Come(LONG session)
{
    struct addrinfo want, *found = NULL;
    char port[16], to[128];
    SOCKET s;
    Hello hello;
    BYTE *whole;
    int yes = 1, n, wait, there = 0;
    EnterCriticalSection(&g_lock);
    strcpy_s(to, sizeof to, g_to);
    sprintf_s(port, sizeof port, "%d", g_port);
    LeaveCriticalSection(&g_lock);
    memset(&want, 0, sizeof want);
    want.ai_family = AF_INET;
    want.ai_socktype = SOCK_STREAM;
    if (getaddrinfo(to, port, &want, &found) || !found)
        return 0;
    s = socket(AF_INET, SOCK_STREAM, IPPROTO_TCP);
    Quiet(s);
    connect(s, found->ai_addr, (int)found->ai_addrlen);
    for (wait = 0; wait < 40 && !there && session == g_session; wait++)
    {
        fd_set w, e;
        struct timeval moment = {0, 100000};
        FD_ZERO(&w);
        FD_ZERO(&e);
        FD_SET(s, &w);
        FD_SET(s, &e);
        n = select(0, NULL, &w, &e, &moment);
        if (n < 0 || (n > 0 && FD_ISSET(s, &e)))
            break;
        there = n > 0 && FD_ISSET(s, &w);
    }
    EnterCriticalSection(&g_lock);
    if (!there || session != g_session)
    {
        LeaveCriticalSection(&g_lock);
        closesocket(s);
        freeaddrinfo(found);
        return 0;
    }
    setsockopt(s, IPPROTO_TCP, TCP_NODELAY, (char *)&yes, sizeof yes);
    memset(&g_peers[0], 0, sizeof g_peers[0]);
    g_peers[0].tcp = s;
    g_peers[0].on = 1;
    g_peers[0].heard = GetTickCount();
    memcpy(&g_peers[0].udp, found->ai_addr, sizeof g_peers[0].udp);
    g_peers[0].udp_known = 1;
    hello.protocol = PROTOCOL;
    hello.content = g_content;
    memcpy(hello.name, g_name, NAME);
    n = (int)strlen(g_about);
    if ((whole = (BYTE *)malloc(sizeof hello + n)) != NULL)
    {
        memcpy(whole, &hello, sizeof hello);
        memcpy(whole + sizeof hello, g_about, n);
        Send(&g_peers[0], HELLO, 0, 0, whole, (int)sizeof hello + n);
        free(whole);
    }
    LeaveCriticalSection(&g_lock);
    freeaddrinfo(found);
    return 1;
}

static DWORD WINAPI Works(LPVOID of)
{
    LONG session = (LONG)(LONG_PTR)of;
    DWORD asked = 0;
    while (session == g_session)
    {
        fd_set r, w;
        struct timeval wait = {0, 8000};
        DWORD now = GetTickCount();
        int i;
        if (!g_host && !g_peers[0].on && (g_refused || g_rest || !Come(session)))
        {
            if (!g_refused && !g_rest)
                g_tries++;
            g_rest = 0;
            for (i = 0; i < 15 && session == g_session; i++)
                Sleep(100);
            continue;
        }
        FD_ZERO(&r);
        FD_ZERO(&w);
        EnterCriticalSection(&g_lock);
        if (session != g_session)
        {
            LeaveCriticalSection(&g_lock);
            break;
        }
        if (g_listen != INVALID_SOCKET)
            FD_SET(g_listen, &r);
        FD_SET(g_udp, &r);
        for (i = 0; i < MAX_PLAYERS; i++)
            if (g_peers[i].on)
            {
                FD_SET(g_peers[i].tcp, &r);
                if (g_peers[i].out_have > g_peers[i].out_from)
                    FD_SET(g_peers[i].tcp, &w);
            }
        LeaveCriticalSection(&g_lock);
        if (select(0, &r, &w, NULL, &wait) < 0)
            Sleep(5);
        EnterCriticalSection(&g_lock);
        if (session != g_session)
        {
            LeaveCriticalSection(&g_lock);
            break;
        }
        for (i = 0; i < MAX_PLAYERS; i++)
        {
            if (g_peers[i].on && FD_ISSET(g_peers[i].tcp, &r) && !Read(i))
                Leaves(i, "closed");
            if (g_peers[i].on && !Flush(&g_peers[i]))
                Leaves(i, "broken");
            if (g_peers[i].on && now - g_peers[i].heard > (DWORD)(g_peers[i].on == 2 ? SILENCE : 5000) && (int)(now - g_peers[i].heard) > 0)
                Leaves(i, "silent");
        }
        if (now - asked >= 1000)
        {
            asked = now;
            for (i = 0; i < MAX_PLAYERS; i++)
                if (g_peers[i].on == 2)
                {
                    Send(&g_peers[i], PING, g_me, i, &now, 4);
                    /* and the way for the snapshots stays open */
                    if (!g_host)
                        ShotOut(&g_peers[i], g_me, NULL, 0);
                }
        }
        if (g_listen != INVALID_SOCKET && FD_ISSET(g_listen, &r))
            Take();
        SeeOff(0);
        ReadShots();
        LeaveCriticalSection(&g_lock);
    }
    return 0;
}

/* once: the lock, the room for the snapshots */
static int Made(void)
{
    WSADATA data;
    if (g_made)
        return g_made > 0;
    g_made = -1;
    if (WSAStartup(MAKEWORD(2, 2), &data) || (g_shots = calloc(SHOTS, sizeof *g_shots)) == NULL)
        return 0;
    InitializeCriticalSection(&g_lock);
    g_made = 1;
    return 1;
}

static void Shut(SOCKET *s)
{
    if (*s != INVALID_SOCKET)
        closesocket(*s);
    *s = INVALID_SOCKET;
}

void WireEnd(void)
{
    Message *m;
    int i;
    if (g_made < 1)
        return;
    EnterCriticalSection(&g_lock);
    InterlockedIncrement(&g_session);
    if (g_udp != INVALID_SOCKET)
        Log("wire ends");
    for (i = 0; i < MAX_PLAYERS; i++)
    {
        Peer *p = &g_peers[i];
        if (p->on)
        {
            Flush(p);
            shutdown(p->tcp, SD_SEND);
            closesocket(p->tcp);
            free(p->in);
            free(p->out);
        }
        memset(p, 0, sizeof *p);
        g_players[i].here = 0;
        g_players[i].name[0] = 0;
    }
    SeeOff(1);
    Shut(&g_listen);
    Shut(&g_udp);
    while ((m = g_first) != NULL)
    {
        g_first = m->next;
        free(m);
    }
    g_last = NULL;
    g_waiting = 0;
    /* (the game takes them out in its own thread: they are passed over, not emptied) */
    g_shot_out = g_shot_in;
    g_me = -1;
    g_host = g_refused = g_tries = g_rest = 0;
    LeaveCriticalSection(&g_lock);
}

static int Begin(const char *name, DWORD content, const char *about)
{
    int big = 1 << 18;
    if (!Made())
        return 0;
    WireEnd();
    g_udp = socket(AF_INET, SOCK_DGRAM, IPPROTO_UDP);
    if (g_udp == INVALID_SOCKET)
        return 0;
    Quiet(g_udp);
    setsockopt(g_udp, SOL_SOCKET, SO_RCVBUF, (char *)&big, sizeof big);
    setsockopt(g_udp, SOL_SOCKET, SO_SNDBUF, (char *)&big, sizeof big);
    Named(g_name, name);
    g_content = content;
    strncpy_s(g_about, sizeof g_about, about ? about : "", _TRUNCATE);
    return 1;
}

static int Runs(void)
{
    HANDLE t = CreateThread(NULL, 0, Works, (LPVOID)(LONG_PTR)g_session, 0, NULL);
    if (t)
    {
        /* (it sleeps nearly all the time, and what comes and goes must not wait its turn behind whatever else takes the processor) */
        SetThreadPriority(t, THREAD_PRIORITY_HIGHEST);
        CloseHandle(t);
    }
    return t != NULL;
}

int WireHost(const char *at, int port, const char *name, DWORD content, const char *about, int most)
{
    struct sockaddr_in here;
    int yes = 1;
    if (!Begin(name, content, about))
        return 0;
    memset(&here, 0, sizeof here);
    here.sin_family = AF_INET;
    here.sin_port = htons((u_short)port);
    if (!at[0] || inet_pton(AF_INET, at, &here.sin_addr) != 1)
        here.sin_addr.s_addr = htonl(INADDR_ANY);
    g_listen = socket(AF_INET, SOCK_STREAM, IPPROTO_TCP);
    /* nobody else is to take the port away from us */
    setsockopt(g_listen, SOL_SOCKET, SO_EXCLUSIVEADDRUSE, (char *)&yes, sizeof yes);
    if (bind(g_listen, (struct sockaddr *)&here, sizeof here) || listen(g_listen, 4) || bind(g_udp, (struct sockaddr *)&here, sizeof here))
    {
        Log("wire port %d is taken (%d)", port, WSAGetLastError());
        Shut(&g_listen);
        Shut(&g_udp);
        return 0;
    }
    Quiet(g_listen);
    g_host = 1;
    g_port = port;
    g_most = most < 2 ? 2 : most > MAX_PLAYERS ? MAX_PLAYERS : most;
    memcpy(g_players[0].name, g_name, NAME);
    g_players[0].here = 1;
    g_me = 0;
    Log("wire host at port %d", port);
    return Runs();
}

int WireJoin(const char *to, int port, const char *name, DWORD content, const char *about)
{
    struct sockaddr_in here;
    if (!Begin(name, content, about))
        return 0;
    memset(&here, 0, sizeof here);
    here.sin_family = AF_INET;
    here.sin_addr.s_addr = htonl(INADDR_ANY);
    if (bind(g_udp, (struct sockaddr *)&here, sizeof here))
    {
        Shut(&g_udp);
        return 0;
    }
    strcpy_s(g_to, sizeof g_to, to);
    g_port = port;
    Log("wire goes to port %d", port);
    return Runs();
}

/* ------------------------------------------------------------------ games in the home network */

static SOCKET g_seek = INVALID_SOCKET;

void WireSeekEnd(void) { Shut(&g_seek); }

/* asked in every frame while the list is shown: a word to everybody once a second and a half, the answers as they come. How many there are now */
int WireSeek(const char *at, int port, DWORD content, NearGame *list, int most)
{
    static DWORD said;
    DWORD now = GetTickCount();
    int i, k, n = 0, yes = 1;
    if (!Made())
        return 0;
    if (g_seek == INVALID_SOCKET)
    {
        if ((g_seek = socket(AF_INET, SOCK_DGRAM, IPPROTO_UDP)) == INVALID_SOCKET)
            return 0;
        Quiet(g_seek);
        setsockopt(g_seek, SOL_SOCKET, SO_BROADCAST, (char *)&yes, sizeof yes);
        said = now - 5000;
        memset(list, 0, most * sizeof *list);
    }
    if (now - said >= 1500)
    {
        Seek ask = {{'E', 'C', 'K', '?'}, PROTOCOL};
        struct sockaddr_in to;
        said = now;
        memset(&to, 0, sizeof to);
        to.sin_family = AF_INET;
        to.sin_port = htons((u_short)port);
        if (!at[0] || inet_pton(AF_INET, at, &to.sin_addr) != 1)
            to.sin_addr.s_addr = htonl(INADDR_BROADCAST);
        sendto(g_seek, (char *)&ask, sizeof ask, 0, (struct sockaddr *)&to, sizeof to);
    }
    for (;;)
    {
        Here here;
        struct sockaddr_in from;
        char where[48];
        int len = sizeof from, got = recvfrom(g_seek, (char *)&here, sizeof here, 0, (struct sockaddr *)&from, &len);
        if (got < 0 && WSAGetLastError() == WSAECONNRESET)
            continue;
        if (got < 0)
            break;
        if (got != sizeof here || memcmp(here.mark, "ECK!", 4) || !inet_ntop(AF_INET, &from.sin_addr, where, sizeof where))
            continue;
        for (i = 0, k = -1; i < most; i++)
            if (list[i].seen && !strcmp(list[i].at, where) && list[i].port == here.port)
                k = i;
            else if (k < 0 && !list[i].seen)
                k = i;
        if (k < 0)
            continue;
        strcpy_s(list[k].at, sizeof list[k].at, where);
        Named(list[k].name, here.name);
        list[k].port = here.port;
        list[k].players = min(here.players, MAX_PLAYERS);
        list[k].most = min(here.most, MAX_PLAYERS);
        list[k].same = here.protocol == PROTOCOL && here.content == content;
        list[k].seen = now | 1;
    }
    for (i = 0; i < most; i++)
    {
        /* (the moment it was seen may be one before the beginning of this one: it is never nought) */
        if (list[i].seen && (int)(now - list[i].seen) > 6000)
            memset(&list[i], 0, sizeof *list);
        n += list[i].seen != 0;
    }
    return n;
}

int WireAddresses(char list[][24], int most)
{
    struct addrinfo want, *found = NULL, *one;
    char name[256];
    int n = 0, pass;
    if (!Made() || gethostname(name, sizeof name))
        return 0;
    memset(&want, 0, sizeof want);
    want.ai_family = AF_INET;
    want.ai_socktype = SOCK_STREAM;
    if (getaddrinfo(name, NULL, &want, &found))
        return 0;
    for (pass = 0; pass < 2; pass++)
        for (one = found; one && n < most; one = one->ai_next)
        {
            const BYTE *a = (const BYTE *)&((const struct sockaddr_in *)one->ai_addr)->sin_addr;
            int home = a[0] == 10 || a[0] == 25 || a[0] == 26 || (a[0] == 192 && a[1] == 168) || (a[0] == 172 && a[1] >= 16 && a[1] < 32);
            if (a[0] == 127 || a[0] == 0 || (a[0] == 169 && a[1] == 254) || home == pass)
                continue;
            sprintf_s(list[n++], 24, "%d.%d.%d.%d", a[0], a[1], a[2], a[3]);
        }
    freeaddrinfo(found);
    return n;
}
