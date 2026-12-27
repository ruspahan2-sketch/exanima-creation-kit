/* the tops of the rooms, for the views from behind and out of the eyes (eck_ceiling.c) */
#pragma once
#include <windows.h>
#include "eck_vault.h"

void CeilingStart(BYTE *image);         /* before the first level is read */
void CeilingLate(void);                 /* after HideStart had its turn: without it there are none */
int CeilingIs(const BYTE *thing);       /* the thing of the scene is one of them */
int CeilingOuter(const BYTE *thing);    /* the thing is the black other side of one, for who looks at it from outside */
int CeilingSeen(BYTE *part);            /* they are drawn in a view along the ground of this part of the level: it has no sky, or they lie under a lid of the kit's */
int CeilingOut(const BYTE *thing, int tops); /* the thing is not to be drawn: a top where none are seen, such a lid where they are */
Point *CeilingPoints(const BYTE *node, int *corners);   /* the corners of a node of the level's, three to a triangle, where they are in it; the caller frees them */
