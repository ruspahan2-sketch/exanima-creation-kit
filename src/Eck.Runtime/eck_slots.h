/* eck_slots.c: places for the saves, in the menus of the game; nothing without eck_slots.txt next to the exe. Called once from the module's thread, before the mends (they stand in the place of what it checks) */
#pragma once
#include "eck_game.h"
#include "eck_slotfile.h"

void SlotsStart(BYTE *image, const wchar_t *dir);
/* each frame, in the thread that draws, the scene is there and nothing over it yet: the picture of what the key has just saved */
void SlotsScene(void);
/* the key has made its save (eck_saves.c, SaveNow) */
void SlotsQuick(void);
/* a window of the kit's own is open over the menu */
int SlotsShown(void);
/* the story that is played now, as its save has it, stays in the place «before» */
void SlotsKeep(void);

/* An item more in a menu of the game's: its words (kept; the English ones where the game does not speak Russian), in which menu — 0: the first one, 2: that of the story that is played —, after which of the game's own items there. «there» — whether
   the menu has it (NULL — always), «able» — whether it can be chosen now; «anywhere» — not only in a story: in the arena as well. All before SlotsStart */
typedef struct { const char *russian, *english; int kind, after; int (*there)(void), (*able)(void); void (*chosen)(BYTE *menu); int anywhere; } MenuItem;
void MenuAdd(const MenuItem *item);
void MenuAnew(void);                    /* the words of an item are others now: the menu of the game measures them again */
void MenuCover(BYTE *menu);             /* a window lies over it now */
void MenuFirst(BYTE *menu);             /* it is the first menu, and what it offers has changed: the game puts it together anew */
void MenuFree(BYTE *menu);              /* it has gone */
void MenuChoose(BYTE *menu, int item);  /* one of the game's own, by its number in its own list */
int MenuAble(BYTE *menu, int item);     /* 1 — it can be chosen */
