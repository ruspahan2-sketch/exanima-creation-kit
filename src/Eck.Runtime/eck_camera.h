/* the view over the shoulder and the view out of the eyes (eck_camera.c); by the key of eck_play.txt */
#pragma once
#include "eck_game.h"

enum { VIEW_GAME, VIEW_BEHIND, VIEW_EYES, VIEWS };

int CameraStart(BYTE *image, int view, int tell);   /* 1 — it can be done here; view — which it begins with; tell — more in the log */
void CameraHook(void);                              /* in the main thread, once */
int CameraNext(void);                               /* the next of the three; which one it is now */
void CameraSet(int view);                           /* this one */
/* eck_camera_sky.c: the sky under the scene, for a camera with these axes; after AirFrame */
void CameraSky(const float axes[9]);
void CameraFar(BYTE *lens);                         /* what is far off and the sky, behind all that is solid (eck_hide.c calls it there) */
int CameraDraws(BYTE *lens);                        /* 1 — the picture that is being drawn is ours: the view's own, not that of the figure in the bag */
int CameraReady(void);                              /* 1 — it leads the functions of its Places away (eck_open.c goes by it) */
int CameraView(void);                               /* which is wanted: the game's own while there is nobody whose eyes they could be */
