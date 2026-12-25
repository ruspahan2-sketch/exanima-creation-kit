/* levels under the open sky: no black over the houses, roofs that go from over the player (eck_open.c); by eck_open.txt */
#pragma once
#include <windows.h>

void OpenStart(BYTE *image, const wchar_t *dir);
void OpenLate(BYTE *image);     /* after CameraStart had its turn */
void OpenRooms(BYTE *rooms);    /* once a frame, after the game has found which rooms are seen */
int OpenLook(BYTE *sector);         /* before the things of this part of the scene are looked through: 1 - for a view along the ground */
int OpenBehind(const float *ball);  /* for such a view: the thing lies behind the haze, or is a few dots, or stands behind a house */
int OpenCasts(BYTE *thing, const float *ball);  /* for such a view: the thing throws a shadow of the sun that could be seen */
int OpenCountry(void);              /* 1 - the level is a country under the sky, not rooms: one sees far there (eck_far.c) */
int OpenUnderSky(const BYTE *part); /* 1 - this part of its scene lies under the sky, 0 - within a house */
int OpenRoof(const BYTE *node);     /* 1 - a roof of the kit's, or a tower: the game does not take them for anything that stands in one's way */
int OpenHere(const float *at);      /* 1 - this place lies under the sky, 0 - in a room of a house, in a crypt */
float OpenHill(float box[4]);       /* a hill over a cellar in the level that is in: x, z of the corners of the box round its rooms; how high their ceiling lies. 0 - there is none */
const BYTE *OpenHillNode(short (**cells)[2], int *count);   /* that hill among the things of the level, NULL - there is none; the cells of the cellar */
float OpenBeside(const float *at);  /* a place in the cellar under that hill, or in a cell beside it: how high its ceiling lies; 0 - it is none of these */
int OpenHalf(int down);             /* the middle of the level, in cells from its corner: across, down */
int Lead(DWORD call, DWORD was, void *ours);    /* a call of the game's (E8) goes to ours; 1 - done */
