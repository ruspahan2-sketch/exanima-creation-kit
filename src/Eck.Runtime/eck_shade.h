/* the maps of shadows with less work, in the views from behind and out of the eyes (eck_shade.c) */
#pragma once
#include <windows.h>

void ShadeStart(BYTE *image);       /* after the views have looked at the game */
void ShadeSees(BYTE *thing);        /* every thing of the parts of the scene that are shown, once a picture, for such a view */
