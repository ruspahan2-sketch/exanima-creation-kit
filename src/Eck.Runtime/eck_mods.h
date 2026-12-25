/* eck_mods.c: the mods this copy of the game knows, switched on and off in the menu of the game (the user's point 83). The list is written by the kit: Mods\mods.txt of a player's copy, eck_mods.txt beside the
   exe of the kit's test copy */
#pragma once
#include <windows.h>

/* how a mod comes into the game: its files go into the packages of the copy (it is built anew for that), it is a wish of the module's (switched at once), it is the project that is being tried out */
enum { MOD_BUILT, MOD_MODULE, MOD_OWN };

typedef struct
{
    int on, in;                                 /* the player's wish; what the copy is built of now */
    int way;
    char id[64], version[32], sha[72], file[160], feature[32];
    char title[2][96], author[96];              /* by the letters of the game's font; the title in Russian, in English */
    char wide[2][160];                          /* the titles as the file has them (UTF-8): for the wire */
    int line;
} Mod;

void ModsStart(const wchar_t *dir);
int ModsThere(void);                            /* 1 — there is a list, be it empty */
int ModsTrial(void);                            /* 1 — it is that of the kit's test copy: nothing can be switched there */
int ModsCount(void);
const Mod *ModAt(int i);
int ModsSwitch(int i);                          /* the wish turns; written down at once. 0 — it could not be */
int ModsWaiting(void);                          /* how many are not as the player wants them: the copy is to be built anew */
int ModsSeconds(void);                          /* how long that takes, as it took the last time; 0 — nobody knows */
int ModsApply(int russian);                     /* 1 — the kit's helper has been started: it looks whether the wanted mods go together, waits till the game has ended, builds the copy and starts it again */
int ModsReady(void);                            /* 0 — it still looks; 1 — they do, and it waits for the end of the game; -1 — it cannot be done, and ModsNote says why */
void ModsCancel(void);                          /* the player has thought better of it, while it still looked */
int ModsLook(int russian);                      /* 1 — there are files in the folder that are not in the list, and the helper has been started to look at them; the list is read again when it has */
const char *ModsNote(int russian);              /* what the helper has to say, NULL — nothing; said once */
void ModsFolder(void);                          /* the folder of the mods, in the explorer */

/* What is played here, for the network: the mods the copy is built of as a number (0 — none) and in words, a line for each */
DWORD ModsPrint(void);
const char *ModsAbout(void);
/* the difference to what the host has told of his: a sentence or some for the player */
void ModsDiffer(const char *theirs, int russian, char *out, int size);

/* a wish of the module's that is a mod: -1 — this copy knows none of that name, 0 — off, 1 — on; the word when it is switched */
int ModsFeature(const char *name);
void ModsWatch(const char *name, void (*fn)(int on));
