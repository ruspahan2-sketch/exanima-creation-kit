/* eck_menu.c: «СЕТЕВАЯ ИГРА» and «МОДЫ» in the menus of the game, their windows. Nothing without the line «menu» of eck_net.txt or a list of mods */
#pragma once
#include "eck_game.h"

void MenusStart(BYTE *image, const wchar_t *dir);       /* after the network and the mods have been read, before SlotsStart */
int MenuShown(void);                                    /* 1 — one of these windows is open, or a word of theirs */
int MenuEscape(void);                                   /* Esc: 1 — something of these has been closed by it */
int MenuGather(void);                                   /* the first menu is back and a game together still waits for its player: 1 — its window is open again */
