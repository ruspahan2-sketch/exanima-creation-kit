/* an ability of a project's own as the module has it (eck_abilities.c reads and runs them; the moves of close combat, eck_moves.c, say when some of them begin) */
#pragma once
#include <windows.h>

enum
{
    OP_END,
    /* conditions: yes — the next step, no — «other» */
    OP_TARGET = 1, OP_NEAR, OP_HEALTH, OP_FOCUS, OP_DOWN, OP_ENEMY, OP_CHANCE, OP_ARMED, OP_PICK, OP_SWITCHED, OP_HAS,
    /* effects */
    OP_PUSH = 20, OP_SHOCK, OP_HURT, OP_HEAL, OP_REFOCUS, OP_PROJECTILE, OP_POWER, OP_SOUND, OP_TEXT, OP_SCRIPT, OP_DASH, OP_MOTION, OP_VOICE, OP_BOOST,
    OP_SIGNAL, OP_SPAWN, OP_CALL, OP_GIVE, OP_TAKE, OP_MOVE,
    /* flow */
    OP_WAIT = 40, OP_REPEAT,
    /* effects again */
    OP_LEVEL = 50, OP_SAVE, OP_ITEM, OP_REMOVE, OP_GO, OP_LEVER, OP_FILM, OP_SLOW, OP_WEATHER, OP_HOUR, OP_TRADE, OP_GUARD
};

typedef struct
{
    int op, who, next, other;
    float a, b, c, d, e, f;
    char *text;       /* a constant string of the game's language: length and count of owners before it */
    int text_length;
    void *sound;
} Step;

/* a number of 32 bits stands in a step as two halves */
#define ID_OF(s) ((DWORD)(s)->a | (DWORD)(s)->b << 16)

/* KIND_EVENT: the blocks of an event of a level; nobody uses it, the world's thread begins it */
enum { KIND_INSTANT, KIND_LASTING, KIND_PASSIVE, KIND_EVENT };

/* What begins an ability besides its place on the bar (the player's; one that he has learned): Alt with the left button of the mouse — in the place of the game's blow; the same, but with a weapon in
   the hand the game's thrust stays; he was knocked down and is about to rise; he has just been wounded, and less than a third of his health is left. And the moves of close combat (0.9.77, the user's
   point 76): two quick clicks; a plain blow, now and then; Alt and the button while he crouches; a leg flies at him; somebody strikes at him; two quick clicks meanwhile; he lies on his belly and
   goes aside. (Eck.Core AbilityStart) */
enum { BY_BAR, BY_ALT_CLICK, BY_ALT_CLICK_UNARMED, BY_FALL, BY_HURT, BY_DOUBLE, BY_BLOW, BY_ALT_X, BY_KICKED, BY_GUARD, BY_COUNTER, BY_PRONE, BY_COUNT };

typedef struct
{
    DWORD identity;
    int kind, windup, motion, cooldown, period, grant, first, count;
    float cost, upkeep;
    int creatures;    /* a creature that has it uses it in a fight and rests from it so many milliseconds at most (Rest); 0 — only the player */
    int by;           /* BY_… */
    int back;         /* BY_FALL: only when he has fallen on his back */
    int onehand;      /* not with a weapon that is held by both hands */
    int bare;         /* only with both hands empty */
    int move;         /* it is learned among the moves of close combat (the window K): the number of its picture there, from 1; 0 — in the tree of powers */
    char *name, *name_en, *about, *about_en, *key, *key_en;     /* what the window says of it; the English ones may be missing */
    DWORD ready;      /* the world's clock when it can be used again (the player's) */
    DWORD used;       /* when the player used it last (of two that begin alike the other one is next) */
    DWORD tried;
} Ability;

/* a key that is used says so: the movement of the ability goes left for right (no power has this bit: seven techniques there are) */
#define KEY_MIRRORED 0x80000000u

int AbilityCount(void);
Ability *AbilityAt(int i);
const Step *AbilityStep(const Ability *a, int op);      /* its first step of this kind; NULL — it has none */
int Knows(BYTE *who, DWORD identity);
BYTE *Studied(BYTE *who, DWORD identity);               /* the entry of his record, 16 bytes; what he knows of it is at +4 */
void Teach(BYTE *who, DWORD identity, DWORD what);      /* writes it, a new one if there is none */
int HandsFull(BYTE *who);                               /* a weapon that is held by both */
int HandsBare(BYTE *who);                               /* nothing in either, no shield */
void AbilityBegin(BYTE *who, const Ability *a, DWORD marks);     /* used as by its key, in the main thread */
int CanAct(BYTE *who);                                  /* the game lets him begin something with his hands now */
int CreatureMay(BYTE *who, Ability *a, DWORD now);      /* a creature's move that begins by itself: 1 — it has rested from the last time, and rests again from now on */
int Hostile(BYTE *who, BYTE *to);
