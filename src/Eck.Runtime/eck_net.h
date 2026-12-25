/* what the parts of the game together have in common: bodies (eck_net.c), things and doors (eck_things.c) */
#pragma once
#include "eck_game.h"
#include "eck_wire.h"

/* what a packet of snapshots is made of: whose the next one is, then his number — of things the time — then what is told of it */
enum { OF_PLAYER = 1, OF_CREATURE, OF_THING };

/* messages that come whole and in order */
enum
{
    SAY_LOOK = WIRE_OWN, SAY_WHERE, SAY_BLOW, SAY_STEP, SAY_WHO, SAY_BEING, SAY_TIME, SAY_SOUND,
    SAY_ASK, SAY_ALL, SAY_REST, SAY_NEW, SAY_GONE, SAY_LOCK, SAY_WANT, SAY_HOLDS, SAY_GO, SAY_SKY
};

/* eck_net.c */
BYTE *PutTurn(BYTE *p, const float q[4]);               /* a turn in six bytes */
const BYTE *GetTurn(const BYTE *p, float q[4]);
void Points(BYTE *body, const float rows[9], const float place[3], float out[4][3]);
DWORD Hash(DWORD h, const void *data, size_t n);
int Sane(const float *v, int n, float most);
/* the record of a thing by its number; 0 — there is none. A record of another copy's thing among those of this save: its number here */
int ItemRead(DWORD id, const BYTE **data, DWORD *size, DWORD *flags);
int ItemWhole(const BYTE *data, DWORD size);
DWORD ItemAdd(const BYTE *data, DWORD size, DWORD flags);
BYTE *NetMine(void);                                    /* this player's own body */
int NetLed(const BYTE *who);                            /* 1 — another game counts this character */
int NetHere(int place);                                 /* 1 — that player is in the same level */
int NetOwns(DWORD number);                              /* 1 — the number of a thing that is here only on a body another copy counts */
int NetInside(const float place[3]);                    /* 1 — in the grid of the level */
int NetTell(void);                                      /* how much of what happens goes into the log */
int NetEvery(void);                                     /* a snapshot once in so many steps */
int NetDelay(void);                                     /* it is shown so many milliseconds later */
int NetPlay(int place, double *play);                   /* 1 — the moment of that player's world that is shown now, by his body */
BYTE *NetBody(int from, int of, DWORD id);              /* the body here of whom another game speaks of; NULL — there is none */
int NetNumber(const BYTE *who, DWORD *id);              /* the other way, of one who is counted here: OF_PLAYER, OF_CREATURE */
int NetAny(const BYTE *who, DWORD *id);                 /* of anybody */

/* eck_things.c: the things of the level and its doors. Whoever touches a thing leads it; everybody else sees it where he has it */
void ThingsBegin(BYTE *image);
void ThingsLevel(BYTE *scene);                          /* another level, or none */
void ThingsStep(DWORD now);                             /* before each step of the world */
void ThingsHeard(int from, int type, const BYTE *data, int size);
int ThingsShot(int from, DWORD time, const BYTE *data, int size);   /* the bytes it took; 0 — it is not whole */
void ThingsGone(int place);                             /* a player has gone, or is in another level */

/* eck_stores.c: what chests and people hold */
void StoresBegin(BYTE *image);
void StoresLevel(BYTE *scene);
void StoresTell(int to, BYTE *scene, DWORD one);        /* all of it to one who comes; one — only what this character holds */
void StoresHeard(int from, const BYTE *data, int size);
void LaterBegin(void);
void LaterWatch(void);
void Later(JobFn fn, void *data);                       /* a job for the main thread */
int WorkerIdle(void);                                    /* main thread: 1 — the records of things may be written, things and characters made */
int LeavesNow(void);                                     /* 1 — an object may leave the scene */
DWORD StoreNumber(DWORD number, const BYTE *data, DWORD size, DWORD flags);     /* main thread: the number here of a record of another copy's thing */
