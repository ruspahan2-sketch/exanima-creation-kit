/* eck_skills.c: the movements of a project's own in the game's window of skills (the key K), beside «Close Combat»: they are shown, learned and chosen there (0.9.77, the user's point 76).
   The research: research/evidence/abilities_report.md, «The window K» */
#pragma once
#include <windows.h>

/* strings of the game's language (GameString), already in the language of the game */
typedef struct
{
    DWORD identity;
    const char *name, *about, *key;     /* what begins it, in words: the heading it stands under */
    int start, only, icon;              /* those with one start stand together; of these only one may be on at a time; the number of its picture in eck_moves.bin */
} SkillMove;

/* eck_abilities.c gives these three */
int SkillMoves(const SkillMove **list);                     /* how many this game has, sorted by start; the list stays where it is */
int MoveKnown(BYTE *who, DWORD identity, int *progress);    /* 0 — no, 1 — he studies it (progress 0…4095), 2 — he knows it */
/* writes the entry of his record; 4096 — he knows it. One that is studied is best written as its progress alone, without the game's mark 0x2000: only one thing has that at a time, and choosing a power in
   the tree takes it from whatever had it (0x1D3950); one that is known as 0x1FFF: with 0x4000, as a granted power has it, it would take of what he can hold of the powers (0x1DD800) */
void MoveLearn(BYTE *who, DWORD identity, int progress);

/* 1 — he uses it: a creature whatever it knows, the player what he knows and has switched on in the window (a new one is on; where only one of a start may be, the first is) */
int MoveOn(BYTE *who, DWORD identity);

/* 1 — there are movements he does not know, and he studies none: a word about the key K helps him */
int SkillsIdle(BYTE *who);

/* called once from the module's thread, after AbilitiesStart; nothing without movements */
void SkillsStart(BYTE *image, const wchar_t *dir);
