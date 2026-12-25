/* one sees into the water: its bottom and whatever stands in it, the less the deeper it lies (eck_deep.c) */
#pragma once
#include <windows.h>

/* a fragment shader of the game's, or one the haze has been put into already: with the look into the water in it (free), or NULL - it is not the one the sheets of water are drawn by */
char *DeepShader(const char *text);
int DeepLinked(unsigned program);       /* 1 - it is one of those */
/* the picture has been wiped and is drawn anew by this lens (of the view: +0x50 its camera) */
void DeepFrame(BYTE *lens);
void DeepBehind(void);                  /* a sheet of water is about to be drawn: what has been drawn so far lies behind it */
int DeepReady(void);                    /* 1 - the pictures of the water may tell of its foam and its depth instead of its colour (WaterDraw) */
void DeepRaw(int raw);                  /* they do now, or they do not */
