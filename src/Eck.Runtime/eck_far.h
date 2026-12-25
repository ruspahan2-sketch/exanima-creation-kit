/* the country far off, in the views from behind and out of the eyes: light copies of the ground, the houses, the trees and the rocks (eck_far.c) */
#pragma once
#include <windows.h>

void FarStart(BYTE *image);
/* in the thread that draws, when all that is solid and near has been drawn: what lies far off, with its depth; before the sky */
void FarDraw(BYTE *camera);
/* 1 - the thing has a copy there, and is drawn by it now: it is so far (its middle, its radius; how far off the middle is, squared) */
int FarHas(const BYTE *thing, float radius, float away);
float FarEnd(void);     /* how far one sees with them, cm; 0 - there are none (yet) */
