/* eck_keep.c: what the module's parts keep in the saves of the game (0.9.72) */
#pragma once
#include <windows.h>

/* a part of a save beside the player's data («_playerdata»): written, read and forgotten when they are */
typedef struct
{
    const char *name;                           /* 15 letters at most, the kit's begin with _eck_ */
    DWORD magic;                                /* the first word of the part: another one — it is not of this kind, or newer */
    int most;                                   /* so many words at most */
    int (*write)(DWORD *to);                    /* how many words it has put there; 0 — there is nothing to keep */
    void (*read)(const DWORD *from, int words); /* a save has been opened; 0 — it has no such part */
    void (*anew)(void);                         /* a new story has begun */
} KeptPart;

/* in the main thread, once the queues of the game are there. 1 — the game's saves will have it; 0 — other functions stand where the game keeps its own: the part lasts as long as the game runs */
int KeepWith(const KeptPart *part);
