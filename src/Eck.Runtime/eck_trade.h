/* eck_trade.c: traders of the levels, by the game's own shop (0.9.72) */
#pragma once
#include <windows.h>

/* the number a phrase of a talk opens the trade by: «GameEvent(EC7ADE);» (src/Eck.Core/Trade/TradeEdits.cs has the same) */
#define TRADE_EVENT 0xEC7ADEu

/* nothing without eck_trade.txt next to the exe */
void TradeStart(BYTE *image, const wchar_t *dir);
int TradeOn(void);
/* 0 — he sells nothing (or is dead), 1 — a double click opens his trade, 2 — he trades, and a phrase of his own talk opens it */
int TradeWith(BYTE *who);
void TradeAsk(BYTE *who);                       /* any thread: his window opens when he can trade now; else the screen says why not */
BYTE *TradeNearest(void);                       /* the main thread: whom the game's key of talks would choose now, when he trades */
char *TradeWords(BYTE *who, char **name);       /* what stands over his head under the cursor; NULL — nothing */
int TradeIsOpen(void);

/* eck_play.c: a word in the middle of the screen, for a while */
void PlayTell(char *words);
