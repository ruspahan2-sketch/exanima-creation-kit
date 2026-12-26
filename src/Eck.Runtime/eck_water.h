/* the water of a level (eck_water.c) */
#pragma once
#include "eck_game.h"

/* begins it: nothing without eck_water.bin next to the exe */
void WaterStart(BYTE *image, const wchar_t *dir);
/* the sheet of water that is drawn over a place of the level he is in: 0 - there is none, 1 - a pool, 2 - a sea; how high it lies, how high the ground under it does, cm (-1e9 - so deep that the map does not tell) */
int WaterSheet(float x, float z, float *sheet, float *bottom);
/* how high the sheet of the sea lies that goes on past the rim of the level he is in; -1e9 — there is none. In the thread that draws */
float WaterSea(void);
/* the thread of the world's steps: somebody is about to read or to change the numbers of his gaits (+0x12C0). The water has its own over them while he wades: those of before come back first */
void WaterHandsOff(BYTE *who);
