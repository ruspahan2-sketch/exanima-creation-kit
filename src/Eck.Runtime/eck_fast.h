/* the same picture with less work: what the calls of OpenGL repeat is done once (eck_fast.c) */
#pragma once
#include <windows.h>

void FastStart(BYTE *image, const wchar_t *dir);
void FastLate(BYTE *image);
void FastEnter(void);       /* round the game's function that draws the ground: every cell of it is drawn into all pictures in turn */
void FastLeave(void);
unsigned FastProgram(void); /* the program the game has set last */
void FastAfter(void);       /* the module has drawn something by itself, by the driver's own functions */
char *FastShader(const char *text, int vertex);
