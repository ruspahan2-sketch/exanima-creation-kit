/* faults of the game's own put right (eck_mend.c) */
#pragma once
#include "eck_game.h"

extern __declspec(thread) int g_guess;      /* this thread reads what may not be there, and minds a fault itself: the log says nothing of it */

void MendStart(BYTE *image);
void WorldStands(void);     /* the world has been told to stand (0x499860 above 0): waits till it does, till the step it is in is over */
