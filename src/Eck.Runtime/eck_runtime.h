/* what the parts of the ECK runtime module share */
#pragma once
#include <windows.h>

typedef struct
{
    const char *name;
    DWORD rva;
    int length;
    const char *bytes; /* hex; "??" = any byte */
} Site;

void Log(const char *fmt, ...);

/* 1 = the bytes are there, 0 = different, -1 = not readable */
int SiteMatches(const BYTE *image, const Site *s);

/* eck_abilities.c: powers of the project's own; nothing without eck_abilities.txt next to the exe. 1 — on: the player's «use a power» is theirs */
int AbilitiesStart(BYTE *image, const wchar_t *dir);
void AbilitiesWatch(void);

/* eck_words.c: the game's words in Russian, the choice of the language in its settings; nothing without eck_words.bin next to the exe */
void WordsStart(BYTE *image, const wchar_t *dir);

/* eck_hero.c: the character a new story begins with, as the project has it; nothing without eck_hero.bin next to the exe */
void HeroStart(BYTE *image, const wchar_t *dir);

/* eck_body.c: the bag with what the character's body is, its growth; nothing without eck_body.txt next to the exe. Loaded before the hero's part, which asks
   what he begins as; begun after it */
int BodyLoad(BYTE *image, const wchar_t *dir);
void BodyStart(void);
void BodyWatch(void);

/* eck_net.c: a game together over the network; nothing without eck_net.txt next to the exe. Loaded before the parts that lead bodies, begun last */
void NetLoad(BYTE *image, const wchar_t *dir);
void NetStart(BYTE *image, const wchar_t *dir);

/* eck_play.c: another's body for the player, bars of health; nothing without eck_play.txt next to the exe */
void PlayStart(BYTE *image, const wchar_t *dir, int powers);
void PlayWatch(void);
