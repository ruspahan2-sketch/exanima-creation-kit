/* the haze of the open air in the views from behind and out of the eyes: one and the same for the sky, the far country and everything the game draws (eck_air.c) */
#pragma once
#include "eck_game.h"

/* what the programs know of it: a block of numbers they all share. On (eye's fourth) - 0: the game's own fog; 1: the haze; 2: the eye is in the water, and the haze is the water (`base`: how high its sheet lies) */
typedef struct
{
    float eye[3], on;
    float sun[3], sea;          /* where its light comes from; how high the calm sea lies (below -1e8: there is none) */
    float away[3], dense;       /* the colour of the haze with the sun behind one; how thick it is where it lies, 1/cm */
    float towards[3], thin;     /* the same looking towards the sun; how soon it thins out upwards, 1/cm */
    float shine[3], base;       /* what the sun adds to it round itself; how high it lies */
    float begins, end[2], clock;    /* the air about him is clear so far; where what the game draws goes into the haze for good (from, till); seconds */
    float light[3], night;      /* the light of the sun as the game has it; 1 - it is night */
    float above[3], clouds;     /* the sky overhead; how much of it the clouds take */
    float wind, open, land[2];  /* there is a sky over the level (in the game's own view too, where `on` is 0); so far from its middle it has ground or water of its own, less a cell */
    float up[3], spare1, side[3], spare2;   /* the light of the open air on what faces the sky, on a wall */
} Air;

/* the functions for a shader: the block, eckAir (what the haze looks like that way), eckLeft (how much is left of a thing there), eckThrough (a colour through the haze), eckSkyLeft (of the sky that way) */
const char *AirText(void);
/* after it: eckSky (the sky that way), eckSea (the sea far off: a place of its surface, which way one looks there), both without the haze before them */
const char *SkyText(void);
/* a text of eck_looks.rc after `before`, without its remarks (free), or NULL */
char *LookText(const char *name, const char *before);
#define AIR_BINDING 13

void AirStart(BYTE *image);     /* after the views have looked at the game (CameraStart) */
int AirHooked(void);            /* 1 - it is asked at the beginning of every picture */
/* before a picture is drawn: the environment of the scene (NULL - it has no sky), the camera's place, whether it is one of our views */
void AirFrame(BYTE *env, const float *eye, int ours);
const Air *AirNow(void);
/* a fragment shader of the game's: with our haze in it (free), or NULL - it has nothing of a haze */
char *AirShader(const char *text);
/* a program that has one of them in it, or one of the module's own */
void AirLinked(unsigned program);
