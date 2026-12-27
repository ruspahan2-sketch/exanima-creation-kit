/* faults of the game's own put right (eck_mend.c) */
#pragma once
#include "eck_game.h"

extern __declspec(thread) int g_guess;      /* this thread reads what may not be there, and minds a fault itself: the log says nothing of it */

void MendStart(BYTE *image);
void LightHurries(void);    /* somebody waits for the thread that finds how the light falls without standing still: for a second it does not stand behind the others */
int LevelGoes(void);        /* 1 — the level is being taken apart and another one read, or the game ends: nobody is to be asked for in it any more */
void WorldStands(void);     /* the world has been told to stand (0x499860 above 0): waits till it does, till the step it is in is over */
