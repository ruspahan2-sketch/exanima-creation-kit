/* the wire between the copies of a game together (eck_wire.c): who is there, messages that come whole and in order, snapshots that may be lost */
#pragma once
#include <windows.h>

#define MAX_PLAYERS 4
#define NAME 32
#define WIRE_ALL (-1)
#define WIRE_OWN 16             /* the types below are the wire's own */
#define SHOT_PACKET 1200        /* fits into one packet everywhere */

typedef struct Message
{
    struct Message *next;
    int type, from, size;
    BYTE data[1];
} Message;

/* the wire's news for the game, as messages of its own: somebody has come, has gone; this copy has a place (from — its own); it was refused or is alone again */
enum { NEWS_CAME = 1, NEWS_GONE, NEWS_PLACE, NEWS_NO, NEWS_LOST };

/* content — what both must have the same: the levels and the mods as one number; about — the same in words, for who is refused (its text comes back to him with NEWS_NO: a word — «version», «content»,
   «full» —, a line feed, the host's own words). The host listens at that port of «at» (empty — of every address of the computer) */
int WireHost(const char *at, int port, const char *name, DWORD content, const char *about, int most);
int WireJoin(const char *to, int port, const char *name, DWORD content, const char *about);
void WireEnd(void);                     /* everybody is told by the connection itself; it can be begun again */
void WirePatience(int once);            /* 1 — who has been refused does not ask again by himself */
enum { WIRE_OFF, WIRE_GOES, WIRE_ASKS, WIRE_IN, WIRE_REFUSED };
int WireState(int *tries);              /* of a guest: he looks for the host (so many times in vain), is about to be greeted, is in, was refused */
/* games in the home network. WireSeek — once in a while while somebody looks for them (at — only there, for a try on one computer); 0 ends it */
typedef struct { char at[48], name[NAME]; int port, players, most, same; DWORD seen; } NearGame;
int WireSeek(const char *at, int port, DWORD content, NearGame *list, int most);
void WireSeekEnd(void);
int WireAddresses(char list[][24], int most);     /* those of this computer, a home network's and one between friends (Radmin VPN, Hamachi) first */
#define MOST_ABOUT 6000
int WireMe(void);                       /* this copy's place: 0 — the host; -1 — none yet */
void WireHolds(int on);                 /* the thread of the world, as its work before a step begins and ends: till then its place stays, even if the connection goes */
int WireHere(int place);
const char *WireName(int place);
int WireTrip(int place);                /* there and back, milliseconds */
void WireSay(int to, int type, const void *data, int size);
void WireNote(void (*note)(int type, int from, const BYTE *data, int size));    /* called for every message as it comes, in the thread of the wire: nothing is to be done there but to remember */
Message *WireHear(void);                /* the next one, or NULL; the caller frees it (free) */
void WireShot(const void *data, int size);
int WireShotHear(int *from, BYTE *out, int most);
void WireShotsOff(int from);            /* what waits of his is not heard any more (for whoever notes a message, in the thread of the wire) */
