/* what the parts of the module that work inside the game share: where the game keeps things, how its characters are read
   (V 0.9.5.2g; every part compares the places of the code it uses first) */
#pragma once
#include "eck_runtime.h"

#define MAIN_QUEUE 0x499990   /* taken out once a frame of the main loop (FUN_1000263c0) */
#define SIM_QUEUE 0x49B9D0    /* taken out before each step of the world (FUN_10008bce0) */
#define QUEUE_LOCK 0x808
#define PLAYER 0x4F0830       /* the character the player leads: his own, or the one whose body he has taken */
#define POSSESSED 0x4F0840    /* his own body while he is in another, else 0 */
#define SIM_CLOCK 0x49B970    /* milliseconds of the steps of the world that has made one last: the level's, or the small one with the figure of an open bag */
#define WORLDS 0x49C230       /* how many worlds there are, +0x10 — their list: each has its scene (+0x48) and its own clock (+0x54) */
#define LOCALE 0x2E8210       /* the number of the level: 2 — exanima01, 3 — exanima02 … (what «InLocale» asks) */
#define GATE 0x2BA6A0         /* by which of its gates he has come into the level, -1 — by none: where the story begins */
#define IN_LEVEL 0x4EFF70     /* 0 while a level goes away and another comes (FUN_1001250e0, FUN_100124ff0) */

extern BYTE *g_image;
#define GAME(rva) (g_image + (rva))
#define U32AT(p, o) (*(DWORD *)((BYTE *)(p) + (o)))
#define F32AT(p, o) (*(float *)((BYTE *)(p) + (o)))
#define PTRAT(p, o) (*(BYTE **)((BYTE *)(p) + (o)))

/* eck_runtime.c: the clock of the level the player is in, milliseconds; stands while the game is paused */
DWORD SimNow(void);
#define SIM_NOW() SimNow()

/* milliseconds since a kept moment. A moment is kept with its lowest bit set, so that it is never nought - then it may lie one ahead of the clock it was read from: that is nought milliseconds, not four thousand million */
static __inline DWORD Elapsed(DWORD now, DWORD kept)
{
    int d = (int)(now - kept);
    return d > 0 ? (DWORD)d : 0;
}
/* the level he is in: another number after every change */
DWORD LevelNow(BYTE *scene);
void LevelAnew(void);       /* the next one is another whatever it looks like: a save is being opened */

typedef char (*JobFn)(void *data);
typedef __int64 (*QueueFn)(void *queue, JobFn fn, void *data);
typedef float (*FeelingFn)(BYTE *of, BYTE *toward);
typedef int (*DispatchFn)(DWORD key, BYTE *who);

/* eck_abilities.c */
char *GameString(const char *s, int n);
BYTE *SceneOf(BYTE *who);
int FloorThere(BYTE *scene, float at[3]);               /* the height of the floor at a place that is the nearest one to its height, by the map the game's walkers go by; 0 - there is none */
int RoomThere(BYTE *scene, float at[3]);                /* the same, and no wall and no edge is too near for somebody to stand there */
int AsideThere(BYTE *scene, const float there[3], float x, float z, float far_, float at[3]);   /* a place so far from another one, that way: he can stand there and walk there */
void StandThere(BYTE *who, const float at[3]);          /* he stands there at once, with what he holds */
int Alive(BYTE *who);
float Health(BYTE *who);
int People(BYTE *scene, BYTE **out, int most);         /* those who stand in the zones of the level */
int Everybody(BYTE *scene, BYTE **out, int most);      /* and the dead who have lain there since a save was loaded */
void ZonesMend(BYTE *scene);        /* before the steps of the world: nobody who is gone is among them */
BYTE *FoeBefore(BYTE *who, float far_, float turn);
BYTE *FriendBefore(BYTE *who, float far_, float turn);      /* another player: a blow of the leg may be meant for him too */
BYTE *StrangerBefore(BYTE *who, float far_, float turn);    /* somebody who is neither foe nor friend */
int PeopleNear(BYTE *who, float far_, BYTE **out, int most);
BYTE *PersonOf(BYTE *scene, BYTE *record);
BYTE *PersonById(BYTE *scene, DWORD id);
void StepFrom(BYTE *who, BYTE *on, int op, const float *n, const char *text);
int StandBeside(BYTE *who, const float there[3], float far_, int first);
int BodyAt(const BYTE *body, const float at[3]);        /* 1 — whoever stands at this place stands in this body */
int GamePlaces(void);
void Swish(BYTE *who, const float at[3]);
void StruckDown(BYTE *him, const float at[3]);     /* the sound of the blow that fells him, and his voice */
int Boosted(BYTE *who, int what);   /* a power of the project's changes a number of his now: 0 — speed, 1 — quickness, 2 — strength, 3 — balance */

/* somebody is taken out of the level (eck_net.c): whoever keeps him by his address forgets him. For the thread of the world's steps */
void AbilitiesGone(const BYTE *who);
void MotionsGone(const BYTE *who);
void PlayGone(const BYTE *who);

/* eck_motions.c: clips of the project's own. An order is what began one (0 — it did not); told in turn: whom the limb that strikes has touched, then how it ended */
enum { FILM_PLAYS, FILM_DONE, FILM_BROKEN, FILM_TOUCHED };
int MotionsStart(BYTE *image, const wchar_t *dir);
int MotionFits(BYTE *who, DWORD id, int reach);
float MotionReach(BYTE *who, DWORD id);
LONG MotionPlay(BYTE *who, DWORD id, float speed, int mirrored);
int MotionLook(LONG order, BYTE **touched, float at[3], float *power);
int MotionStrikes(BYTE *who, BYTE **to);    /* 1 — a movement with a blow leads him, and the blow is still on its way; whom it is for */
int MotionGiveWay(BYTE *who, float seconds);    /* a movement that has begun less than so long ago ends for another one */
int MotionGuard(BYTE *who, DWORD id, int ms);   /* his arms are held as a clip has them for so long from now, the rest of him is the game's */
float MotionGuarded(BYTE *who);                 /* how far they are up, 0…1 */
int MotionEvades(BYTE *who);                    /* 1 — he ducks: a leg that flies high goes over him */
int MotionDown(BYTE *who);
int MotionOnBack(BYTE *who);
int MotionOnBelly(BYTE *who);
BYTE *MotionPart(BYTE *who, int bone);      /* of his body, by the number of the bone from 0 */
int MotionLed(BYTE *who);                   /* 1 — a clip leads him now */
int MotionRises(BYTE *who);                 /* 1 — and raises him from the floor */
int MotionFelled(BYTE *who);                /* 1 — a blow on the head has just struck him off his feet */
/* a leg or an arm of a clip has met a body another game counts: how it is thrown is told there (NetStep with this op): the speed of the limb, what the one who strikes weighs, the bone
   (from 1; 0 — a shield), what becomes of him */
#define STEP_THROWN 0x70
enum { THROWN_ON, THROWN_DOWN, THROWN_REELS, THROWN_SWEPT };
void MotionThrown(BYTE *him, BYTE *by, const float *n);
/* a leg flies at a body another game counts: seconds till it is there, 1 — it goes low (eck_moves.c, MoveWarned) */
#define STEP_WARNED 0x71
void MotionsForget(void);

/* eck_net.c: bodies that other games count, shown here. NetWanted — bodies may be led for the network in this process; the rest is called in the place of the game's functions of bodies */
int NetWanted(void);
int NetBroken(void);        /* 1 — a part of it has not found its place in the game: there is no game together in this copy */
int NetOn(void);            /* 1 — a game together is on: it is played, or is being gathered in the first menu */
/* the menu of the game begins and ends it (eck_menu.c); 0 — it could not be. All of these for the main thread */
int NetThere(void);                         /* 1 — the first menu offers it: it is allowed, and the kit's mod of it is on */
int NetOffered(int *port, int *most);       /* 1 — the kit's file allows it: with this port, for so many players */
const char *NetAt(void);                    /* the only address it listens at and looks at; empty — all of them */
int NetHost(const char *name, int port);
int NetJoin(const char *name, const char *to, int port);
void NetEnd(void);
int NetHosts(void);                         /* 1 — it is this copy's */
DWORD NetPrint(void);                       /* what is played here, as a number: only copies with the same one play together */
const char *NetHears(void);                 /* not NULL — the host does not let this copy in: the word why, a line feed, his mods (ModsAbout) */
int PuppetStep(BYTE *who);
void PuppetMove(BYTE *part);
int PuppetHolds(BYTE *part);
int NetBlow(BYTE *who);
void NetBlowDone(BYTE *who);
int NetStep(BYTE *on, int op, const float *n, const char *text);   /* an ability's effect on a body another game counts: 1 — it is told there */
/* how somebody whom another game counts holds himself there; 0 — nothing of this, or he is counted here */
enum { POSTURE_FILM = 1, POSTURE_EVADES = 2, POSTURE_GUARDS = 4 };
int NetPosture(BYTE *who);
int NetGuest(void);         /* 1 — the creatures and the events are the host's */
void NetTime(int keys, int slow, int ms);   /* the pace of the time is one for all who play together: told to the others (as TimeTold takes it) */
void ThingMoved(BYTE *body);        /* eck_things.c: the same for a thing that has no owner */
int NetSilent(const BYTE *who);              /* for so many seconds nothing has come of another player who stands here */
int NetSilentWords(const BYTE *who, char *out, int size);
const char *NetNameOf(const BYTE *who);     /* another player's name, when this is his body here; else NULL */
int NetWaits(char *out, int size);                      /* eck_net.c: 1 - the world stands till the others are in the level too, and the words of it */
int FallenWords(BYTE *who, char *out, int size);    /* what stands over a player who lies there (eck_fallen.c); 0 - nothing */

/* eck_play.c: a power of the game's used by whoever the player leads, also in another's body (the game allows only the one that holds him there) */
int InAnyBody(DispatchFn use, DWORD key, BYTE *who);
int PlayTalks(void);        /* 1 — the one under the pointer, near by, has something to say or to sell */

/* eck_body.c: a technique done is work for the body; what a new story's character begins as */
void BodyWorked(BYTE *who);
int BodyBeginning(void);
void BodyBegins(BYTE *record);

/* eck_time.c: 1 — the game's clock is where it should be; the keys' pace, thousandths of the usual; an ability slows everything so many times for so many seconds, the heart beats meanwhile or not */
int TimeReady(void);
void TimeKeys(int thousandths);
void TimeSlow(float times, float seconds, int heart);
void TimeTold(int keys, int slow, int ms);  /* another player's game has done one or the other: ms > 0 — slow for so long (thousandths), else the keys' pace */
int TimePace(void);                         /* the keys' pace now */
void TimeAlone(void);                       /* nobody is there any more: the pace another has set goes with him */
void PaceTold(int thousandths);             /* eck_play.c: the word about it on the screen */

/* eck_saves.c: the game saved, and back to it; 1 — done */
int SavesStart(BYTE *image, const wchar_t *dir);
int SavesNumber(void);                              /* of the story that is played; 0 — of none */
int SavesWrite(BYTE *player);                       /* into its own save only, the checkpoint stays */
int SavesOpen(int checkpoint, int (*put)(void));    /* through the black screen; «put» puts the files there meanwhile and says under which number */
int SaveNow(BYTE *player);
int LoadSaved(BYTE *player);
void SavesName(const char *words);
void SavesTell(void);

/* eck_words.c: 1 — the player has chosen English in the settings (a copy without the words is Russian); 1 — the game itself speaks Russian now (one without the words does not) */
int WordsEnglish(void);
int WordsRussian(void);
/* the game's own words of a line of a talk that has just been shown, with their {…}, and the names of the two who talk; 0 — not known. The same line in the language of this copy; 0 — as it is */
int WordsWere(const char *shown, int n, char *was, int most, char *first, char *second);
int WordsHere(const char *was, int n, char *out, int most);
void WordsText(char **to, const char *s, int n);    /* a string the game owns; none of it (0) — it is given back */

/* eck_runtime.c: a page the game's calls can reach (their operand is 32 bits); the queues are made while the game starts — 0, they were not */
BYTE *NearPage(void);
BYTE *NearBlock(SIZE_T size);
void *Detour(DWORD rva, int bytes, void *ours);     /* ours in the place of a function; what it gives calls the game's own */
#define MOST_DETOURS 256
int Detours(void);                                       /* so many of them there are */
#define COMES_UP 900000         /* so long the parts wait for a game that comes up, ms */
int QueuesReady(void);
/* 1 — every place is as it should be; else the log says which is not, and what is off */
int PlacesRight(const BYTE *image, const Site *places, int count, const char *what);
