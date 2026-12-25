/* what stands behind something is not drawn, in the views from behind and out of the eyes (eck_hide.c) */
#pragma once
#include <windows.h>

void HideStart(BYTE *image);            /* after the views have looked at the game */
void HideLook(BYTE *sector);            /* round the game's look through the things of a part of the level */
void HideLooked(void);
int HideReady(void);                    /* the card says what is hidden */
int HideTops(void);                     /* the game asks here what is within a view: the tops of the rooms can be left out of its own (eck_ceiling.c) */
float HideGrass(const void *at);         /* how much of the grass whose corners are listed there is drawn, from its end: 1 - all */
int HideSolid(void);                    /* 1 - it is asked when all that is solid of a picture has been drawn: CameraFar is called there */
