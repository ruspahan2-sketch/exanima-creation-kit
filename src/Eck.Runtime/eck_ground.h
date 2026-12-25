/* the ground of a level (eck_ground.c) */
#pragma once
#include "eck_game.h"

void GroundStart(BYTE *image);
void GroundHalf(float half[2]); /* how far the ground of the level the player is in goes from its middle, across and behind, cm; 0 - it has none */
float GroundDark(void);         /* how dark the picture is to be, 0 ... 1: the light of the level is not ready yet */
void GroundSeenFar(void);       /* a view that goes far has just been drawn: the ground gets pages for all of its cells that are near (in the main thread) */
