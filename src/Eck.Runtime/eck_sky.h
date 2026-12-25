/* the sky over a level (eck_sky.c) */
#pragma once
#include "eck_game.h"

/* time — the part of the day, 0 midnight, 0.5 noon; side — where the day goes over the level, half turns; clouds, rain, wind — 0 … 1 (rain above 0.75 with thunder); fog — it hides all so many
   metres away; day — so many seconds a day takes, 0 — it stands; open — the sounds of the open air and no echo */
typedef struct { float time, side, clouds, fog, rain, wind, day; int open; } Sky;
enum { SKY_TIME = 1, SKY_WEATHER = 2 };

void SkyStart(BYTE *image, const wchar_t *dir);
void SkyTo(const Sky *to, int what, float seconds, int told);   /* told — another player's game has asked for it */
int SkyNow(Sky *now);                                           /* 1 — there is one */

/* eck_net.c: to — a place, -1 — everybody else */
void NetSky(int to, const Sky *sky, int what, DWORD ms);
