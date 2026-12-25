/* eck_slotfile.c: the files of the places for the saves (eck_slots.c): a copy of the game's save, its picture, a few words about it */
#pragma once
#include <windows.h>

#define PICTURE_W 160
#define PICTURE_H 90
#define PICTURE_BYTES (PICTURE_W * PICTURE_H * 3)       /* blue, green, red; the lowest row first, as OpenGL and a .bmp have it */

/* the ground of a level that is not the game's own: which one, by a number of the kit's */
#define MOST_GROUNDS 32
typedef struct { char level[16]; DWORD hash; } GroundOf;

typedef struct
{
    int full;           /* there is a save there that can be read */
    int number;         /* of the story it is of: Exanima007 — 7 */
    char level[17];     /* the level he is in, as the game names it */
    char name[17];      /* of the character, by the letters of the game's font; empty — not told */
    int played;         /* seconds */
    SYSTEMTIME when;    /* by the clock of the computer */
    int been;           /* the levels he has been in: the save holds the whole of each, but not its ground */
    char levels[MOST_GROUNDS][16];
    int told;           /* the grounds of the copy it was made in are known */
    int grounds;
    GroundOf ground[MOST_GROUNDS];
} SlotInfo;

/* the level and the time played out of a save of the game; 0 — it is none */
int SaveRead(const wchar_t *path, SlotInfo *info);

/* a place: folder\name.rsg and what lies beside it */
int SlotRead(const wchar_t *folder, const wchar_t *name, SlotInfo *info);
/* 1 — written whole; else what was there is still there. «of» — the file of the kit that says what this copy was built of, NULL — there is none; number, name, when and the grounds are taken of «info» */
int SlotWrite(const wchar_t *folder, const wchar_t *name, const wchar_t *save, const wchar_t *of, const SlotInfo *info, const BYTE *picture);
int SlotDrop(const wchar_t *folder, const wchar_t *name);
/* the story of this place has another number now: written down, when the place is of that character and had that number; 1 — it was */
int SlotNumber(const wchar_t *folder, const wchar_t *name, const char *hero, int was, int number);

int PictureRead(const wchar_t *path, BYTE *picture);
int PictureWrite(const wchar_t *path, const BYTE *picture);

/* one file over another, first beside it and then in its place: nobody ever sees half of it */
int FileOver(const wchar_t *from, const wchar_t *to);
int FileThere(const wchar_t *path);
