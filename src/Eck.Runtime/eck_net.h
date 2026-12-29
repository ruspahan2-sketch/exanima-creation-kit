/* what the parts of the game together have in common: bodies (eck_net.c), things and doors (eck_things.c) */
#pragma once
#include "eck_game.h"
#include "eck_wire.h"

/* what a packet of snapshots is made of: whose the next one is, then his number — of things and of cloth the time — then what is told of it */
enum { OF_PLAYER = 1, OF_CREATURE, OF_THING, OF_HAND, OF_SHEET };

/* messages that come whole and in order */
enum
{
    SAY_LOOK = WIRE_OWN, SAY_WHERE, SAY_BLOW, SAY_STEP, SAY_WHO, SAY_BEING, SAY_TIME, SAY_SOUND,
    SAY_ASK, SAY_ALL, SAY_REST, SAY_NEW, SAY_GONE, SAY_LOCK, SAY_WANT, SAY_HOLDS, SAY_GO, SAY_SKY, SAY_PEOPLE, SAY_PRICE,
    SAY_TIES, SAY_MEET, SAY_WORDS, SAY_CAST, SAY_ENDS, SAY_RUNS, SAY_ALARM, SAY_TURNS, SAY_SHEET, SAY_USED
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
void ItemWrite(DWORD id, const BYTE *data, DWORD size);  /* what is written of it becomes this */
BYTE *NetMine(void);                                    /* this player's own body */
int NetLed(const BYTE *who);                            /* 1 — another game counts this character */
int NetHere(int place);                                 /* 1 — that player is in the same level */
int NetInside(const float place[3]);                    /* 1 — in the grid of the level */
int NetTell(void);                                      /* how much of what happens goes into the log */
int NetEvery(void);                                     /* a snapshot once in so many steps */
int NetLag(int place);                                  /* what comes from that player is shown so many milliseconds later */
int NetAwake(const BYTE *who, int near_);               /* eck_awake.c: 1 — he is to be in the world here, 0 — not; -1 — no other game counts him; -2 — he goes */
void NetPlace(BYTE *who);                               /* where the host has him: he comes back into the world */
int NetPlay(int place, double *play);                   /* 1 — the moment of that player's world that is shown now, by his body */
int NetShown(const BYTE *who, double *play);            /* the same of any body that is led: 1 — it stands in the pose of that moment */
BYTE *NetBody(int from, int of, DWORD id);              /* the body here of whom another game speaks of; NULL — there is none */
int NetNumber(const BYTE *who, DWORD *id);              /* the other way, of one who is counted here: OF_PLAYER, OF_CREATURE */
int NetAny(const BYTE *who, DWORD *id);                 /* of anybody */
void NetGiven(int from, int given);                     /* a word for the player: another has put something into his bag, or has taken it */
void NetTellPeople(int to);                             /* the host: who is in the level, to one who comes */
BYTE *NetCounts(DWORD number);                          /* the host: the creature of that number whom he counts */
int NetSure(const BYTE *who);                           /* 1 — it is known whom of the host's this body stands for; at the host always */
int NetMade(const BYTE *record);                        /* 1 — this is the record of a body made here for another copy's character */
float NetRaised(const BYTE *who);                       /* how far a player who lies there has been raised, 0…1 */
void NetPrice(void);                                    /* this player has been saved from the depth: the host pays */
const char *NetText(const char *what);                  /* the words of a line «say» of the file */
int NetWaits(char *out, int size);                      /* 1 — the world stands till the others have come into the level: the words of it */
void NetSay(const char *what, const char *name);        /* they are shown to the player; «%» is the name */

/* eck_fallen.c: whoever is struck down is raised, searched, dragged by his friends */
int FallenBegin(BYTE *image);
void FallenLevel(BYTE *me, DWORD now);                   /* before the first step of a level */
int NetGoes(void);                                      /* the others go to another level, and this player is to go with them */
void NetLevelGoes(int last);                            /* the main thread, the world stands: the level is about to be taken apart; last — what was still to be done is done, there is nobody of it any more */
void FallenAlone(void);                                 /* the game together is over, or the host is lost, and the level goes on */
void FallenStep(BYTE *me, BYTE *scene, DWORD now);      /* before each step of the world */
int FallenShot(BYTE *out);                              /* goes with every snapshot of this player: the bytes it took */
int FallenHeard(int from, DWORD id, const BYTE *p, int size);
float FallenRaised(void);
void FallenPrice(int whose);

/* eck_roles.c: what people are to each other — roles, companions —, whom a companion goes after, who talks with whom and what is said */
int RolesBegin(BYTE *image);
void RolesLevel(void);
void RolesStep(BYTE *scene, DWORD now);                 /* before each step of the world, */
void RolesAlone(BYTE *image);                           /* a copy that has the network and is played alone */
void RolesAgain(void);                                  /* somebody has come who has not been told */
void RolesHeard(int from, int type, const BYTE *data, int size);
void RolesName(BYTE *record, int place);                /* main thread: the number of a body made here; place — the player's, -1 — a creature */
void RolesStrange(BYTE *record);                        /* a record out of another copy: the numbers in it are not those of this one */
void RolesUnseen(BYTE *who);                            /* main thread: he goes, no talk and no words are his any more */
void RolesGone(BYTE *who);                              /* the same for the talks alone, in the world's thread */

/* eck_powers.c: the game's own powers. What one uses is done in every game, by each to those it counts */
int PowersBegin(BYTE *image);
void PowersLevel(void);
void PowersAlone(void);                                 /* the game together is over, the level goes on */
void PowersStep(DWORD now);                             /* before each step of the world */
void PowersAgain(void);                                 /* somebody has come who has not been told */
void PowersHeard(int from, int type, const BYTE *data, int size);
void PowersLed(BYTE *who);                              /* in the step of a body another game counts */
void PowersGone(BYTE *who);                             /* the world's thread: nothing of his is held or lasts any longer */
int PowersKeep(const BYTE *who);                        /* 1 — an effect that is still under way has his address: he is not to be freed */
void PowersForget(const BYTE *who);                     /* he is freed */
int PowersLeader(BYTE *who);                            /* the host: whose power of the mind this creature follows; -1 — nobody's of the others */
void PowersLeft(int place);                             /* a player has gone, or is in another level */
BYTE *PowersHold(float *to, float *hard, int *slowed);  /* the body this player holds or throws by force, where to and how hard it is pulled; NULL — none */

/* eck_alarm.c: the golems that guard, their alarm, and whom they carry out */
int AlarmBegin(BYTE *image);
void AlarmHeard(int from, const BYTE *data, int size);
int AlarmCarries(BYTE *me);                             /* this player lies there and would come to himself: 1 — the golems have carried him out */
int AlarmSleeps(const BYTE *who);                       /* 1 — a golem that waits for an alarm */
int AlarmShown(BYTE *who, int sleeps);                  /* in the step of a led creature: it is so here too; 1 — the weights of its parts have changed */

/* eck_awake.c: the creatures of the host are awake round everybody who plays, not round him alone */
int AwakeBegin(BYTE *image);
void AwakeLevel(void);
void AwakeStep(BYTE *scene, int together);              /* before each step of the world */
int AwakeNear(const BYTE *mind);                        /* the game's own answer: this player is near him */
int AwakeTurns(const BYTE *who);                        /* 1 — he is about to come into the world or to leave it: a job of the main thread has his address */

/* eck_things.c: the things of the level and its doors. Whoever touches a thing leads it; everybody else sees it where he has it */
int ThingsBegin(BYTE *image);                           /* 1 — they go round; so do the stores */
void ThingsLevel(BYTE *scene);                          /* another level, or none */
void ThingsStep(DWORD now);                             /* before each step of the world */
void ThingsSeen(void);                                  /* the main thread, each picture: what lies still is seen where it lies */
void ThingsHeard(int from, int type, const BYTE *data, int size);
int ThingsShot(int from, DWORD time, const BYTE *data, int size);   /* the bytes it took; 0 — it is not whole */
void ThingsGone(int place);                             /* a player has gone, or is in another level */
int ThingsNumber(const BYTE *body, DWORD *id);          /* 1 — it is a thing that goes round: its number in every game */
BYTE *ThingsBody(DWORD id);
void ThingsForget(const BYTE *who);                     /* he is freed: nothing is his throw any more */
void ThingsPressed(BYTE *node);                         /* the main thread: this player has clicked a thing of the level; a button is his from now on */
void ThingsAnew(const BYTE *node);                      /* the main thread: what lies in the level has been used, cleaned or mended where it lies: told anew */
int ThingsOurs(BYTE *body);                             /* 1 — how it moves is counted here: a part of somebody, what he holds, what this player has just thrown */

/* eck_uses.c: what somebody uses: a salve on another, a brick that opens a door, a hand of stone */
int UsesBegin(BYTE *image);
void UsesLevel(BYTE *scene);                            /* another level, or none */
void UsesHeard(int from, const BYTE *data, int size);
int UsesSpent(const BYTE *node);                        /* 1 — a salve, an elixir, a stone that mends: some of it is used up */

/* eck_cloth.c: the flags and curtains of the level. Whoever goes through one leads it */
int SheetsBegin(BYTE *image);
void SheetsLevel(void);                                 /* another level, or none */
void SheetsStep(DWORD now);                             /* before each step of the world */
void SheetsGone(int place);
int SheetShot(int from, DWORD time, const BYTE *data, int size);    /* the bytes it took; 0 — it is not whole */
void SheetHeard(int from, const BYTE *data, int size);

/* eck_stores.c: what chests and people hold */
int StoresBegin(BYTE *image);
DWORD StoreTag(void);                                   /* the first half of the names this copy gives */
void StoreName(DWORD here, DWORD *tag, DWORD *number);  /* the name of a thing by its number here */
void StoreSame(DWORD tag, DWORD number, DWORD here);    /* a thing another copy tells of is this one */
DWORD StoreNumber(DWORD tag, DWORD number, const BYTE *data, DWORD size, DWORD flags);     /* main thread: the number here of what has that name, with what is written of it; a new one if there is none */
void StoresLevel(BYTE *scene);
void StoresTell(int to, BYTE *scene, DWORD one);        /* all of the level to one who comes; without a level: what this character holds; 0 — what this player does */
void StoresHeard(int from, const BYTE *data, int size);
void StoresTook(int of, DWORD id, DWORD number, DWORD marks);     /* this player has taken it: of — 0: up from the floor, id — its number in the level */
void StoresBoth(int from, WORD id);                     /* another has taken up a thing of the level that is not here any more */
LONG StoresUnseen(BYTE *who);                           /* the windows that show him are shut, in the main thread; StoresNotSeen — it is done */
int StoresNotSeen(LONG asked);
int StoresSearches(void);                               /* the place of the player whose things this one looks through where he lies; -1 — nobody's */
void LaterBegin(void);
void LaterWatch(void);
void LaterAll(void);                                    /* the main thread, when the level goes: all of them now */
void Later(JobFn fn, void *data);                       /* a job for the main thread */
int WorkerDresses(void);                                 /* 1 — the level's own people are still being made, one after another */
int WorkerFree(void);                                    /* main thread: 1 — the thread that dresses has nothing to do */
int WorkerIdle(void);                                    /* main thread: 1 — the records of things may be written, things and characters made */
int LeavesNow(void);                                     /* 1 — an object may leave the scene */
