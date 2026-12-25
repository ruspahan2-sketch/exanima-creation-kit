/* the moves of close combat (eck_moves.c): what begins them — clicks, keys, a foe's blow; the hands held before him (0.9.77, the user's points 76, 77) */
#pragma once
#include "eck_game.h"

/* eck_abilities.c calls these: once a step of the world, for the player and then for the rest; again when the game's own mind has read the mouse (1 — the button is held for a move: the game gets
   nothing of it); how much of a creature's bar is looked after here, not by its turns; a new level */
void MovesStep(BYTE *player, DWORD now);
int MovesPress(BYTE *who, DWORD now);
int MovesWanted(void);          /* 1 — there are abilities that begin by the mouse */
void MovesForget(void);
/* begins by itself, by what happens to him: a creature does not choose the moment for it */
int MoveByItself(int by);

/* a leg flies at him: he may duck under it (eck_motions.c; from another game — StepFrom). n: seconds till it is there; 1 — it goes low */
void MoveWarned(BYTE *him, BYTE *by, const float *n);

/* how much of a blow of somebody comes through the hands he holds before him: 1 — all of it, he does not */
float MoveShields(BYTE *him, BYTE *by);
/* round the game's count of a blow (0x159A60, +0xC18 of the one who strikes): the game takes so much off every blow on him as +0x1298 says */
typedef struct { BYTE *him; float was; } Shield;
void ShieldUp(BYTE *by, Shield *s);
void ShieldDown(const Shield *s);
