/*
 * Abilities of a project's own (spec §8, §14; 0.9.52) and events of its levels (§11; 0.9.53): run by the kit's module inside the game of a
 * test copy or of a player's copy with a mod.
 *
 * Nothing here happens without the file eck_abilities.txt next to the copy's exe, and nothing on another build: every function of
 * the game this calls and every place it changes is compared with the bytes of V 0.9.5.2g first (Places); one difference — the
 * abilities stay off, the log says which.
 *
 * What it changes in the game's memory: the operands of seven calls — «use a power», the player's (0x1D847E…) and the creatures'
 * (0x1D3856…) — so that a power of a number of ours comes here; every other goes where it went. The rest is calls of the game's
 * own functions, each in the thread the game calls it in: the scene, sounds, words — the main thread; bodies, health, scripts —
 * the thread of the world's steps. Both have a queue for that (FUN_10001a890): an entry that stays in the queue breaks it after 128
 * others (work/trig/queue_sim.py), so the tick puts itself in again each time.
 *
 * The research: research/evidence/abilities_report.md, level_events_report.md.
 */
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include "eck_game.h"
#include "eck_mend.h"
#include "eck_turns.h"
#include "eck_sky.h"
#include "eck_water.h"
#include "eck_keep.h"
#include "eck_trade.h"
#include "eck_ability.h"
#include "eck_moves.h"

#define MAX_ABILITIES 64
#define MAX_STEPS 2048
#define MAX_RUNS 128
#define MAX_BOOSTS 64
#define MAX_TURNS 256
#define MAX_LEFT 32
#define MAX_RULES 256
/* an ability is known by its domain and number (17 and up: the game has none of those); how it binds may have been changed since a creature
   of a level or a saved character got it */
#define OURS 0xFFFFu

/* ------------------------------------------------------------------ the game's functions and data (offsets from the image) */

static const Site Places[] = {
    {"Queue", 0x1A890, 24, "53 57 56 48 8D 64 24 E0 48 89 CB 48 89 D6 4C 89 C7 48 83 BB 08 08 00 00"},
    {"UsePower", 0x1D8478, 62, "48 89 FA 44 89 E1 E8 0D D7 00 00 41 89 C5 EB 38 48 89 FA 44 89 E1 E8 7D 15 07 00 41 89 C5 EB 28 "
                               "48 89 FA 44 89 E1 E8 3D 75 0B 00 41 89 C5 EB 18 48 89 FA 44 89 E1 E8 5D FC 07 00 41 89 C5"},
    {"NpcPower", 0x1D3850, 46, "48 8B 16 8B 4E 08 E8 B5 61 07 00 41 89 C4 EB 20 48 8B 16 8B 4E 08 E8 75 C1 0B 00 41 89 C4 EB 10 "
                               "48 8B 16 8B 4E 08 E8 95 48 08 00 41 89 C4"},
    {"Mind", 0x1E5B90, 24, "53 57 56 41 54 48 8D 64 24 B8 66 0F 7F 74 24 20 66 44 0F 7F 44 24 30 89"},
    {"Force", 0x249A10, 24, "53 57 56 41 54 48 8D 64 24 B8 66 0F 7F 74 24 20 66 44 0F 7F 44 24 30 89"},
    {"Energy", 0x28F9E0, 24, "53 57 56 41 54 48 8D 64 24 B8 66 0F 7F 74 24 20 66 44 0F 7F 44 24 30 89"},
    {"Displace", 0x258110, 24, "53 57 56 41 54 48 8D 64 24 B8 66 0F 7F 74 24 20 66 44 0F 7F 44 24 30 89"},
    {"CanCast", 0x248FE0, 24, "83 B9 F4 0D 00 00 02 75 17 8B 81 18 10 00 00 83 E0 34 76 06 B8 FD FF FF"},
    {"FarFromBox", 0x7A6D0, 24, "53 48 8D 64 24 B0 66 0F 7F 74 24 40 48 89 C8 48 89 D3 48 8B 10 48 89 54"},
    {"PartOf", 0x1041B0, 24, "53 56 48 8D 64 24 C8 89 D3 48 8D 54 24 20 E8 ED FB FF FF 84 C0 75 05 31"},
    {"Motion", 0x179E40, 24, "53 57 56 41 54 48 8D 64 24 D8 48 89 CB 89 D6 44 89 C7 48 83 BB 30 12 00"},
    {"MotionEnd", 0x179DE0, 24, "53 48 8D 64 24 E0 48 89 CB 31 D2 48 C7 83 30 12 00 00 00 00 00 00 48 89"},
    {"Focus", 0x17A640, 32, "53 48 8D 64 24 E0 48 89 CB 0F 28 C1 F3 0F 10 8B 80 0D 00 00 F3 0F 58 C8 F3 0F 11 8B 80 0D 00 00"},
    {"Push", 0x158870, 32, "53 56 48 8D 64 24 C8 48 89 CB 0F 28 CA 44 88 CE 48 8B 02 48 89 44 24 20 8B 42 08 89 44 24 28 8B"},
    {"Shock", 0x17B100, 32, "53 48 8D 64 24 C0 66 0F 7F 74 24 30 48 89 CB 0F 28 F2 48 8B 02 48 89 44 24 20 8B 42 08 89 44 24"},
    {"Hurt", 0x159700, 32, "53 56 48 8D 64 24 D8 48 89 CB 40 30 F6 8B 05 15 28 1C 00 89 83 10 10 00 00 8B 83 F8 0D 00 00 25"},
    {"SoundSet", 0xCCB60, 24, "55 48 89 E5 48 8D 64 24 90 48 89 5D B8 48 89 4D F8 48 8D 05 28 72 1E 00"},
    {"Sound", 0xCD390, 32, "55 48 89 E5 48 8D 64 24 90 48 89 5D B0 48 89 7D B8 48 89 75 C0 4C 89 65 C8 66 0F 7F 75 D0 66 44"},
    {"Projectile", 0x2343A0, 32, "53 57 56 48 8D 64 24 E0 48 89 CB BA 01 00 00 00 48 8D 0D A9 7C 10 00 E8 E4 64 00 00 48 89 C6 48"},
    {"SceneAdd", 0x5A420, 32, "55 48 89 E5 48 8D 64 24 A0 48 89 5D C8 48 89 75 D0 48 89 4D E8 48 89 55 F8 44 89 45 F0 45 85 C0"},
    {"Narrator", 0x1C2D60, 32, "53 48 8D 64 24 E0 48 89 CB 8B 05 C1 72 3A 00 83 E8 01 85 C0 0F 8C 66 00 00 00 B9 FF FF FF FF 90"},
    {"Script", 0x1C51C0, 32, "55 48 89 E5 48 8D 64 24 C0 48 89 4D E8 48 89 55 F8 44 89 45 F0 48 8B 55 E8 48 8B 45 F8 48 89 02"},
    {"Feeling", 0xA9C80, 32, "53 56 48 8D 64 24 D8 48 89 CB 48 89 D6 48 8B 96 A0 10 00 00 48 8B 8B A0 10 00 00 E8 10 2F 11 00"},
    {"Realloc", 0xEE10, 16, "48 8D 64 24 D8 FF 15 1D C7 29 00 90 48 8D 64 24"},
    {"Stance", 0x11CEC0, 26, "48 8D 64 24 D8 88 CA 48 8B 0D A2 2E 3D 00 E8 FD 2F 00 00 90 48 8D 64 24 28 C3"},
    {"Zone", 0x1481E0, 24, "53 57 56 48 8D 64 24 D0 48 89 CB 48 89 D6 48 8B 7B 08 F3 0F 10 46 20 F3"},
    {"Column", 0xC45C0, 24, "48 8D 64 24 F8 4C 8B 89 98 00 00 00 89 D0 66 41 8B 04 41 66 89 04 24 80"},
    {"Way", 0xC7AB0, 24, "53 57 56 41 54 41 55 41 56 41 57 48 8D A4 24 50 FF FF FF 66 0F 7F B4 24"},
    {"Lift", 0x87870, 24, "53 57 56 48 8D 64 24 E0 48 89 CB 81 4B 08 00 04 00 00 C7 83 48 03 00 00"},
    {"Place", 0x171EC0, 24, "53 57 56 41 54 41 55 41 56 41 57 48 8D 64 24 B0 48 89 CB 48 89 54 24 20"},
    {"Drop", 0x877E0, 24, "57 56 31 D2 4C 8B 81 E8 00 00 00 E9 74 00 00 00 49 8B 88 A0 01 00 00 48"},
    {"Settle", 0x1549B0, 24, "53 57 56 41 54 41 55 41 56 48 8D 64 24 C8 48 89 CB 8B 83 68 10 00 00 83"},
    {"Lay", 0x878D0, 24, "53 57 56 48 8D 64 24 E0 48 89 CB 81 63 08 FF FB FF FF 8B 83 30 04 00 00"},
    {"Signal", 0x14A3E0, 24, "53 57 56 41 54 41 55 41 56 48 8D 64 24 B8 48 89 CB 89 D6 44 89 C7 45 89"},
    {"Placed", 0x101830, 24, "53 57 56 31 C0 44 8B 99 C4 03 00 00 45 85 DB 0F 8C 77 00 00 00 41 B8 FF"},
    {"Actor", 0x132430, 24, "53 56 48 8D 64 24 A8 48 89 CA 31 F6 48 8B 0D FD D7 3B 00 48 8B 05 F6 D7"},
    {"Record", 0x1B9FA0, 24, "55 48 89 E5 48 8D 64 24 A0 48 89 4D E8 89 55 F8 4C 89 45 F0 C6 45 E4 00"},
    {"HasItem", 0x1367D0, 24, "53 57 56 41 54 41 55 48 8D 64 24 E0 48 89 CB 89 D6 40 30 FF 48 89 D9 E8"},
    {"GiveItem", 0x136630, 24, "53 57 56 48 8D 64 24 D0 89 CB 89 D6 48 8B 0D ED A1 3B 00 E8 C8 C2 FF FF"},
    {"BagWindow", 0x132910, 24, "31 C0 4C 8B 15 67 6E 36 00 41 8B 92 A8 00 00 00 83 EA 01 85 D2 0F 8C 71"},
    {"BagRead", 0x109900, 24, "53 56 48 8D 64 24 B8 66 0F 7F 74 24 30 48 89 CB 48 89 D6 F3 0F 10 35 25"},
    {"BagShow", 0x109CC0, 24, "53 57 56 41 54 41 55 41 56 48 8D A4 24 08 FF FF FF 48 89 CB 49 89 D4 E8"},
    {"ToLevel", 0x1250E0, 24, "53 57 56 41 54 48 8D 64 24 D8 48 89 CB 40 30 F6 83 3D 79 AE 3C 00 00 0F"},
    {"LeaveBody", 0x1E5AD0, 24, "53 57 56 41 54 48 8D 64 24 D8 48 89 CB 8B 83 A4 0D 00 00 67 8D 70 FF 85"},
    {"Memory", 0xED70, 24, "53 48 8D 64 24 E0 48 89 CB 48 89 D1 FF 15 96 C7 29 00 48 89 03 90 48 8D"},
    {"LevelThing", 0x11CEE0, 24, "53 57 56 48 8D 64 24 E0 89 C8 4C 89 C3 31 F6 48 8B 8B 20 02 00 00 48 8B"},
    {"ThingAt", 0x11D0E0, 24, "53 57 56 48 8D 64 24 E0 48 89 CB 48 8B 83 28 01 00 00 8B 40 08 83 E0 10"},
    {"BodyInto", 0x80160, 24, "53 57 56 41 54 41 55 48 8D 64 24 C0 48 89 CB 48 89 D6 48 8B BB 60 01 00"},
    {"BodyWake", 0x8ADE0, 24, "53 57 56 41 54 48 8D 64 24 D8 48 89 CB 89 D6 80 BB 40 04 00 00 00 74 14"},
    {"SceneRemove", 0x5BED0, 24, "53 56 48 8D 64 24 D8 48 89 D3 44 89 C6 44 8B 81 D4 03 00 00 49 63 C0 48"},
    {"Voice", 0x156100, 32, "53 56 48 8D 64 24 A8 66 0F 7F 74 24 30 66 44 0F 7F 44 24 40 48 89 CB 0F 28 F2 44 0F 28 C3 40 B6"},
    {"Plan", 0xB6740, 24, "55 48 89 E5 48 8D 64 24 A0 48 89 4D E8 48 89 55 F8 44 88 45 F0 48 8B 45"},
    {"Startled", 0xB7060, 24, "53 57 56 48 8D 64 24 C0 66 0F 7F 74 24 30 48 89 CB F3 0F 5A 83 7C 09 00"},
    {"HandsRest", 0x179CF0, 24, "53 56 48 8D 64 24 D8 48 89 CB 89 D6 3B B3 B0 0E 00 00 74 38 48 63 93 B8"},
    {"Waits", 0xBDB20, 24, "53 48 8D 64 24 E0 48 89 CB E8 F2 29 FF FF 84 C0 0F 85 84 00 00 00 66 90"},
    {"Idles", 0xB4420, 24, "53 48 8D 64 24 D0 48 89 CB 48 8B 43 28 80 B8 EA 12 00 00 00 74 0A 48 89"},
    {"OwnWays", 0xB0740, 24, "53 48 8D 64 24 E0 48 89 CB E8 92 FF FF FF C6 83 7A 08 00 00 00 C7 83 B4"},
    {"MyPlace", 0xB41D0, 24, "53 56 48 8D 64 24 D8 48 89 CB 48 8B 53 28 48 8B 82 14 0A 00 00 48 89 83"},
    {"StopWalk", 0xAC020, 24, "53 48 8D 64 24 D0 66 0F 7F 74 24 20 48 89 C8 C7 80 74 08 00 00 00 00 00"},
    {"WalkGoal", 0xAC1D0, 24, "53 48 8D 64 24 D0 48 89 CB 48 8B 02 48 89 44 24 20 8B 42 08 89 44 24 28"},
    {"ZoneAt", 0x143000, 24, "53 57 56 48 8D 64 24 C0 48 89 CB 48 8B 02 48 89 44 24 28 8B 42 08 89 44"},
    {"DoorAjar", 0x149120, 24, "48 89 C8 80 B8 F8 05 00 00 00 74 21 48 8B 88 20 03 00 00 48 63 90 8C 05"},
    {"DoorOpens", 0x149170, 24, "53 48 8D 64 24 E0 48 89 CB 80 BB 04 06 00 00 00 74 0A 48 89 D9 E8 A6 3A"},
    {"Wakes", 0x156A90, 24, "48 8D 64 24 D8 48 89 C8 48 8B 88 E8 10 00 00 03 51 54 89 90 44 10 00 00"},
    {"RoleGone", 0x1BB300, 24, "55 48 89 E5 48 8D A4 24 70 FF FF FF 48 89 5D 90 48 89 7D 98 48 89 75 A0"},
    {"GolemUp", 0x19FF90, 24, "53 48 8D 64 24 D0 48 89 CB 48 8B 43 28 8B 80 A4 12 00 00 25 00 01 00 00"},
    {"Blow", 0xAE9D0, 24, "53 57 56 48 8D 64 24 C0 66 0F 7F 74 24 30 48 89 4C 24 28 31 F6 48 8B 44"},
    {"Peace", 0xBFEA0, 24, "53 57 56 41 54 48 8D A4 24 28 FF FF FF 66 0F 7F B4 24 B0 00 00 00 66 44"},
    {"BlowCall", 0xC288A, 16, "7A 0C 77 0A 48 8B 4D F8 E8 39 C1 FE FF 90 48 8B"},
    {"HisBlow1", 0xBBBA0, 24, "48 8B 4D F8 E8 27 2E FF FF 85 C0 75 0F C7 85 74 FF FF FF 01 00 00 00 E9"},
    {"HisBlow2", 0xBC0EC, 24, "48 8B 4D F8 E8 DB 28 FF FF 85 C0 75 0F C7 85 74 FF FF FF 01 00 00 00 E9"},
};

/* the seven calls whose target becomes ours: the byte E8 is at these offsets (inside UsePower and NpcPower above) */
static const DWORD Calls[] = {0x1D847E, 0x1D848E, 0x1D849E, 0x1D84AE, 0x1D3856, 0x1D3866, 0x1D3876};

#define MIXER 0x4EEC90
#define ACTORS 0x569E80       /* the base of characters made while the game goes (the bit 0x40000000 of their numbers) */
#define CREATE 0x4EF350       /* pointer to the function that takes a wish for a new character */
#define DOOR 0x31AB38         /* TRBDDoor, TRBRotator, TRBPushSurface: what moves in a placed object */
#define LEVER 0x31ACF8
#define PLATE 0x31AEB8
#define KEYS 0x49CDC0         /* the keys of the world that are held: 0xF — walking, 0x20 — running, 0x80 — Alt (the thrust) */
#define KEY_ALT 0x80
#define BUTTONS 0x49CDD0      /* the buttons of the mouse held over the scene: 1 — left */
#define SCRIPT_CONTEXT 0x569F00
#define SCRIPT_CONTEXT_SIZE 0xD0

typedef int (*CanCastFn)(BYTE *who);
typedef char (*MotionFn)(BYTE *who, int slot, DWORD id);
typedef void (*MotionEndFn)(BYTE *who);
typedef void (*FocusFn)(BYTE *who, float amount);
typedef void (*PushFn)(BYTE *who, const float dir[3], float force, char up);
typedef void (*ShockFn)(BYTE *who, const float dir[3], float strength);
typedef char (*HurtFn)(BYTE *who, float blunt, float cut, char kill);
typedef void *(*SoundSetFn)(const char *name);
typedef void (*SoundFn)(void *mixer, void *set, const float at[3], float gain, float pitch, DWORD flags);
typedef BYTE *(*ProjectileFn)(void *scene);
typedef void (*SceneAddFn)(void *scene, BYTE **objects, int last);
typedef char (*NarratorFn)(const char *text, DWORD delay);
typedef int (*ScriptFn)(void *context, const char *text, int length);
typedef void (*ReallocFn)(void *pointer, __int64 size);
typedef char (*VoiceFn)(BYTE *who, int kind, float gain, float pitch);

/* ------------------------------------------------------------------ the project's abilities (eck_abilities.txt) */

/* the steps, what begins an ability, what the module knows of one: eck_ability.h */
#define LITTLE_LEFT 0.34f

/* an event of a level: what is waited for and how often; what is done stands in «what» as the blocks of an ability */
enum { EV_START = 1, EV_DIED, EV_ALL_DEAD, EV_HURT, EV_TOOK, EV_NEAR, EV_SWITCHED, EV_USED, EV_CALLED, EV_MOVED, EV_FIGHT, EV_CAME, EV_STRUCK, EV_REACHED };
enum { ONCE_NEVER, ONCE_VISIT, ONCE_GAME };

typedef struct
{
    int locale, event;
    int once;         /* ONCE_NEVER — every time, but not sooner than after «rest»; ONCE_VISIT — once while he is in the level; ONCE_GAME — the save remembers it */
    int rest;
    DWORD key;        /* the event's own number: for the save and for OP_CALL */
    DWORD id;         /* the creature, the placed object, the thing or the power; 0 — any */
    float a, at[3];
    int known, was, fired, placed;
    /* EV_STRUCK: where the thing was a step ago and how fast it went; how many steps of it are known, whether it has struck since the last look */
    float last[3], speed[3];
    DWORD last_at;
    int steps, struck;
    DWORD ready;
    Ability what;
} Rule;

/* when a creature may use one of its abilities again */
typedef struct
{
    BYTE *who;
    Ability *what;
    DWORD ready;
    int used;
    float was;      /* his health when it was looked at last, for BY_HURT; below 0 — not yet */
    DWORD wish, seen;   /* since when he looks for the moment for it (0 — he does not); when he was seen last to be in the level */
} Turn;

typedef struct
{
    int used, step, phase, cancel, finish, left[8], left_step[8];
    Ability *what;
    BYTE *who, *target, *scene;
    void *vmt;
    DWORD began, last, until;
    BYTE *volatile record;      /* of the character that is being made (OP_SPAWN): it is in the level when somebody has it */
    int waits;
    LONG order;                 /* of the creature that is sent (OP_GO), of the clip that plays (OP_FILM) */
    int branch;                 /* the blocks for one whom a clip has touched: beside the run that plays it */
    float power;                /* of these: how much of their strength the blow has (a series: the last one the most) */
    int mirrored;               /* the clip goes left for right (OP_FILM with d = 2) */
} Run;

typedef struct
{
    int used, what;
    BYTE *who, *scene, *copy, *old;
    float before, set, factor, arms;
    DWORD from, until;
} Boost;

/* a quicker walk comes and goes within this time: at a jerk he falls over his own feet */
#define BOOST_EASE 450

/* a creature of a level with numbers of its own (0.9.54): how many times more of each than its race gives; balance — so much is added */
enum { BE_HEALTH, BE_SPEED, BE_TEMPO, BE_STRENGTH, BE_BALANCE, BE_REACH, BE_NUMBERS };
#define MAX_BEINGS 256
typedef struct
{
    int locale;
    DWORD id;
    float k[BE_NUMBERS];
} Being;

typedef struct
{
    BYTE *who;
    Being *being;
    float tempo, reach, speeds[0x1A0 / 4];
} Special;

static Being g_beings[MAX_BEINGS];
static int g_being_count;
static Special g_specials[MAX_BEINGS];
static DWORD g_being_looked;

static Ability g_abilities[MAX_ABILITIES];
static int g_count;
static Rule g_rules[MAX_RULES];
static int g_rule_count;
static DWORD g_scene_began, g_ruled;
/* everybody of the level at the last look: who has died since; where he stood when he was seen first, and which way he looked */
static struct { BYTE *who; int dead; float home[3], turn, health, before; } g_people[1000];
static int g_people_count;
static struct { DWORD ref; float at[3]; } g_places[64];    /* where the sliding leaves stood when the level began */
static int g_place_count;
static volatile LONG g_used_count;
static DWORD g_used[16];        /* the last powers the player used, a ring */
#define MAX_KEPT 1024
static DWORD g_kept[MAX_KEPT];  /* the events of ONCE_GAME that have happened in this game: a part of its save */
static volatile LONG g_kept_count;
static Step g_steps[MAX_STEPS];
static int g_step_count;
static Run g_runs[MAX_RUNS];
static Boost g_boosts[MAX_BOOSTS];
static Turn g_turns[MAX_TURNS];
static int g_turn_count;
static DWORD g_looked;
static BYTE *g_scene;
static BYTE *g_granted;      /* the player who has got the abilities */
static volatile LONG g_hooked;
static volatile ULONGLONG g_ticked;
static DWORD g_test_at[16], g_test_id[16];
static int g_tests, g_told;    /* a file with «test» lines (the kit's own checks): every step is told */
static float g_boost_objects[MAX_BOOSTS][0x1A0 / 4];

/* a string of the game's language (Free Pascal, constant: count of owners -1) */
char *GameString(const char *s, int n)
{
    BYTE *b = (BYTE *)HeapAlloc(GetProcessHeap(), HEAP_ZERO_MEMORY, 24 + n + 1);
    if (!b)
        return NULL;
    *(WORD *)b = 0;
    *(WORD *)(b + 2) = 1;
    *(__int64 *)(b + 8) = -1;
    *(__int64 *)(b + 16) = n;
    memcpy(b + 24, s, n);
    return (char *)b + 24;
}

/* what the game's window of skills says of a move: a line of its own for each */
static int Said(Ability *a, char *line)
{
    static const char *const heads[] = {"name ", "nameen ", "about ", "abouten ", "key ", "keyen "};
    char **to[6], *p;
    int i;
    to[0] = &a->name;
    to[1] = &a->name_en;
    to[2] = &a->about;
    to[3] = &a->about_en;
    to[4] = &a->key;
    to[5] = &a->key_en;
    for (i = 0; i < 6; i++)
        if (!strncmp(line, heads[i], strlen(heads[i])))
        {
            char *text = line + strlen(heads[i]);
            for (p = text; *p; p++)
                if (*p == '|')
                    *p = '\n';
            *to[i] = GameString(text, (int)strlen(text));
            return 1;
        }
    return 0;
}

static int Load(const wchar_t *dir)
{
    wchar_t path[MAX_PATH];
    FILE *f;
    char line[4096];
    Ability *a = NULL;
    int number = 0, base = 0;
    _snwprintf_s(path, MAX_PATH, _TRUNCATE, L"%s\\eck_abilities.txt", dir);
    if (_wfopen_s(&f, path, L"rb") || !f)
        return 0;
    if (!fgets(line, sizeof line, f) || strncmp(line, "eck-abilities 1", 15))
    {
        Log("abilities off file=%s", "not-ours-or-newer");
        fclose(f);
        return 0;
    }
    while (fgets(line, sizeof line, f))
    {
        int n = (int)strcspn(line, "\r\n");
        line[n] = 0;
        number++;
        if (!strncmp(line, "ability ", 8))
        {
            Ability t;
            memset(&t, 0, sizeof t);
            if (g_count >= MAX_ABILITIES ||
                sscanf_s(line + 8, "%x kind %d cost %f windup %d motion %d cooldown %d upkeep %f period %d grant %d creatures %d by %d back %d", &t.identity, &t.kind, &t.cost,
                         &t.windup, &t.motion, &t.cooldown, &t.upkeep, &t.period, &t.grant, &t.creatures, &t.by, &t.back) < 9)
            {
                Log("abilities bad line %d", number + 1);
                continue;
            }
            t.onehand = strstr(line + 8, " onehand 1") != NULL;
            t.bare = strstr(line + 8, " bare 1") != NULL;
            t.move = strstr(line + 8, " move ") ? atoi(strstr(line + 8, " move ") + 6) : 0;
            t.first = base = g_step_count;
            a = &g_abilities[g_count++];
            *a = t;
        }
        else if (a && a->move && Said(a, line))
            continue;
        else if (!strncmp(line, "event ", 6))
        {
            Rule t;
            memset(&t, 0, sizeof t);
            a = NULL;
            if (g_rule_count >= MAX_RULES ||
                sscanf_s(line + 6, "%d locale %d once %d key %x rest %d id %x a %f at %f %f %f", &t.event, &t.locale, &t.once, &t.key, &t.rest, &t.id, &t.a, &t.at[0],
                         &t.at[1], &t.at[2]) != 10)
            {
                Log("abilities bad line %d", number + 1);
                continue;
            }
            t.what.kind = KIND_EVENT;
            t.what.identity = 0xE0000000u + g_rule_count;
            t.what.first = base = g_step_count;
            g_rules[g_rule_count] = t;
            a = &g_rules[g_rule_count++].what;
        }
        else if (!strncmp(line, "step ", 5) && a && g_step_count < MAX_STEPS)
        {
            Step s;
            int at = 0;
            char *t;
            memset(&s, 0, sizeof s);
            if (sscanf_s(line + 5, "%d who %d next %d other %d a %f b %f c %f d %f e %f f %f%n", &s.op, &s.who, &s.next, &s.other, &s.a, &s.b, &s.c, &s.d, &s.e, &s.f, &at) != 10)
            {
                Log("abilities bad line %d", number + 1);
                continue;
            }
            /* the places of steps are counted from the ability's first; -1 — the end */
            s.next = s.next < 0 ? -1 : base + s.next;
            s.other = s.other < 0 ? -1 : base + s.other;
            t = strstr(line + 5 + at, " text ");
            if (t)
            {
                /* | is a new line */
                char *p;
                t += 6;
                for (p = t; *p; p++)
                    if (*p == '|')
                        *p = '\n';
                s.text_length = (int)strlen(t);
                s.text = GameString(t, s.text_length);
            }
            g_steps[g_step_count++] = s;
            a->count++;
        }
        else if (!strncmp(line, "being ", 6) && g_being_count < MAX_BEINGS)
        {
            Being b;
            if (sscanf_s(line + 6, "locale %d id %x health %f speed %f tempo %f strength %f balance %f reach %f", &b.locale, &b.id, &b.k[0], &b.k[1], &b.k[2], &b.k[3], &b.k[4],
                         &b.k[5]) == 2 + BE_NUMBERS)
                g_beings[g_being_count++] = b;
            else
                Log("abilities bad line %d", number + 1);
        }
        else if (!strncmp(line, "test ", 5) && g_tests < 16)
        {
            float at;
            g_told = 1;
            if (sscanf_s(line + 5, "%f %x", &at, &g_test_id[g_tests]) == 2)
                g_test_at[g_tests++] = (DWORD)(at * 1000);
        }
    }
    fclose(f);
    return g_count + g_rule_count + g_being_count;
}

/* ------------------------------------------------------------------ people */

BYTE *SceneOf(BYTE *who)
{
    BYTE *node = PTRAT(who, 0x18), *world = node ? PTRAT(node, 0x130) : NULL;
    return world ? PTRAT(world, 0x220) : NULL;
}

int Alive(BYTE *who)
{
    return who && !(U32AT(who, 0xDF4) & 0x800);
}

/* how much of his health is left, 0…1: +0xD5C (red) of +0x103C; those of whom the game counts no health (the bit 8 of +0x12A4: the undead, golems)
   lose their vigour by wounds, +0xD58 (FUN_100159700) */
float Health(BYTE *who)
{
    float most = F32AT(who, 0x103C);
    return most > 0 ? F32AT(who, U32AT(who, 0x12A4) & 8 ? 0xD58 : 0xD5C) / most : 0;
}

static float Distance(const float *a, const float *b)
{
    float x = a[0] - b[0], y = a[1] - b[1], z = a[2] - b[2];
    return sqrtf(x * x + y * y + z * z);
}

/* where the hand of the player's cursor, or a creature's eyes, point (the game asks the same for its force powers) */
static void AimOf(BYTE *who, float out[3])
{
    BYTE *ai = PTRAT(who, 0xD40);
    typedef void (*AimFn)(BYTE * ai, float *out);
    ((AimFn)PTRAT(PTRAT(ai, 0), 0x160))(ai, out);
}

/* one of them fights the other or is about to: from -2 on a mind attacks (FUN_1000b17b0); a stranger who only stands near for long is at -1, a
   monster at -20 or -100 at once */
int Hostile(BYTE *who, BYTE *to)
{
    FeelingFn feeling = (FeelingFn)GAME(0xA9C80);
    float mine = feeling(who, to), his = feeling(to, who);
    return mine < -2 || his < -2 || PTRAT(who, 0xE38) == to || PTRAT(to, 0xE38) == who;
}

/* the one meant: kind 0 — nearest to where he aims (within b), 1 — the nearest enemy, 2 — the nearest of all, 3 — himself */
static BYTE *FindTarget(BYTE *who, int kind, float range, float around)
{
    BYTE *ai = PTRAT(who, 0xD40), *best = NULL;
    int n, i;
    float aim[3] = {0, 0, 0}, score = 1e9f;
    if (kind == 3)
        return who;
    if (!ai)
        return NULL;
    if (kind == 0)
        AimOf(who, aim);
    n = (int)U32AT(ai, 0x288);
    for (i = 0; i < n && i < 64; i++)
    {
        BYTE *mark = PTRAT(ai, 0x290 + i * 0x68 + 8), *other;
        float d, s;
        if (!mark || U32AT(mark, 8) != 1)
            continue;
        other = PTRAT(mark, 0x10);
        if (!other || other == who || !Alive(other))
            continue;
        d = Distance((float *)(who + 0xAB4), (float *)(other + 0xAB4));
        if (d > range || (kind == 1 && !Hostile(who, other)))
            continue;
        s = kind == 0 ? Distance(aim, (float *)(other + 0xAB4)) : d;
        if (kind == 0 && s > around)
            continue;
        if (s < score)
        {
            score = s;
            best = other;
        }
    }
    return best;
}

/* ------------------------------------------------------------------ boosts: a number of one character for a time */

static void EndBoost(Boost *b, int touch)
{
    if (touch)
    {
        if (b->what == 0)
        {
            WaterHandsOff(b->who);
            if (PTRAT(b->who, 0x12C0) == b->copy + 0x18)
                PTRAT(b->who, 0x12C0) = b->old + 0x18;
        }
        else
        {
            float *at = (float *)(b->who + (b->what == 1 ? 0xDCC : b->what == 2 ? 0x410 : 0xB0C));
            *at = *at == b->set ? b->before : *at * (b->set != 0 ? b->before / b->set : 1);
            if (b->what == 2)
                F32AT(b->who, 0x998) = b->arms;
        }
    }
    b->used = 0;
}

static void StartBoost(BYTE *who, int what, float factor, int ms)
{
    int i;
    Boost *b = NULL;
    for (i = 0; i < MAX_BOOSTS; i++)
    {
        /* one of a kind at a time: a new one takes the place of the old */
        if (g_boosts[i].used && g_boosts[i].who == who && g_boosts[i].what == what)
            EndBoost(&g_boosts[i], 1);
        if (!g_boosts[i].used && !b)
            b = &g_boosts[i];
    }
    if (!b)
        return;
    memset(b, 0, sizeof *b);
    b->who = who;
    b->what = what;
    b->scene = SceneOf(who);
    b->until = SIM_NOW() + ms;
    if (what == 0)
    {
        /* the speeds are the race's (the object at +0xB00 is shared; +0x12C0 — its four gaits, what the walking reads, or those of a creature with
           numbers of its own): this one gets a copy with its own */
        float *copy = g_boost_objects[b - g_boosts];
        WaterHandsOff(who);
        b->old = PTRAT(who, 0x12C0);
        if (!b->old)
            return;
        b->old -= 0x18;
        memcpy(copy, b->old, 0x1A0);
        b->factor = factor;
        b->from = SIM_NOW();
        b->copy = (BYTE *)copy;
        PTRAT(who, 0x12C0) = b->copy + 0x18;
    }
    else
    {
        float *at = (float *)(who + (what == 1 ? 0xDCC : what == 2 ? 0x410 : 0xB0C));
        b->before = *at;
        b->set = *at * factor;
        *at = b->set;
        if (what == 2)
        {
            /* the strength of the legs and the steps is one number, the force of the arms another (races_report.md: 1.25 of the first) */
            b->arms = F32AT(who, 0x998);
            F32AT(who, 0x998) *= factor;
        }
    }
    b->used = 1;
}

int Boosted(BYTE *who, int what)
{
    int i;
    for (i = 0; i < MAX_BOOSTS; i++)
        if (g_boosts[i].used && g_boosts[i].who == who && g_boosts[i].what == what)
            return 1;
    return 0;
}

/* the speeds of a quickened one at this moment */
static void EaseBoost(Boost *b, DWORD now)
{
    const float *old = (const float *)b->old;
    float *copy = (float *)b->copy, k = 1;
    int g;
    if (now - b->from < BOOST_EASE)
        k = (float)(now - b->from) / BOOST_EASE;
    if (b->until > now && b->until - now < BOOST_EASE && (float)(b->until - now) / BOOST_EASE < k)
        k = (float)(b->until - now) / BOOST_EASE;
    /* the speed alone: with the pace of the steps (the fourth of a gait) made longer too he walks as before (measured) */
    for (g = 0; g < 4; g++)
        copy[6 + g * 5] = old[6 + g * 5] * (1 + (b->factor - 1) * k);
}

/* ------------------------------------------------------------------ what the main thread does */

typedef struct
{
    int op;
    BYTE *who;
    Step *step;
    DWORD id;
    float at[3];
    void *run;
} Job;

static int OnUse(DWORD key, BYTE *who);
static Ability *Find(DWORD key);
static Run *Running(Ability *a, BYTE *who);
static BYTE *Person(BYTE *scene, DWORD id, BYTE *record);
static int Switched(BYTE *scene, DWORD ref);
static BYTE *Moves(BYTE *scene, DWORD ref, DWORD kind);
static void Called(DWORD key, BYTE *player, BYTE *whom, DWORD now);
static void Again(BYTE *who, const Ability *a);
static int Near(BYTE *who, BYTE *scene, float at[3]);
static int Before(BYTE *who, float far_, float at[3]);
static int Away(BYTE *who, BYTE *on, float dir[3]);

/* a creature's mind while its hands do a power: it stands and does not begin a blow (+0x87D, as FUN_1000b7e20 sets it) */
static void Busy(BYTE *who, int on)
{
    BYTE *ai = PTRAT(who, 0xD40);
    if (!ai || who == PTRAT(GAME(PLAYER), 0))
        return;
    ai[0x87D] = (BYTE)on;
    if (on)
        U32AT(ai, 0x970) = SIM_NOW();
}

static char MainJob(void *data)
{
    Job *j = (Job *)data;
    __try
    {
        Step *s = j->step;
        switch (j->op)
        {
        case OP_PROJECTILE:
        {
            /* the game's own force projectile (as «Bolt», FUN_100234550) with other numbers */
            BYTE *scene = SceneOf(j->who), *object = ((ProjectileFn)GAME(0x2343A0))(scene), *force = PTRAT(object, 0x160);
            BYTE *list[1];
            /* the hands throw only from the fighting stance: the game itself takes it for its bolt */
            if (j->who == PTRAT(GAME(PLAYER), 0))
                ((void (*)(char))GAME(0x11CEC0))(1);
            PTRAT(force, 0x80) = j->who;
            PTRAT(force, 0x98) = PTRAT(j->who, 0xE78);
            F32AT(force, 0x7C) = 0;            /* the focus is taken by the ability */
            U32AT(force, 0xE0) = j->id;
            F32AT(force, 0xE8) = s->b;         /* how straight the sixteen parts fly */
            F32AT(force, 0xEC) = s->d;         /* what is left of the speed after a step */
            F32AT(force, 0xF0) = s->a;         /* how long they last, seconds */
            F32AT(force, 0xE4) = s->f;         /* how fast they swell */
            F32AT(force, 0x1F4) = s->e;        /* the push of things */
            F32AT(force, 0x1F8) = s->c;        /* the push of people */
            /* the rest as «Bolt» has it (FUN_100234550): without them nothing is seen and nothing is struck */
            F32AT(force, 0xF4) = 0.75f;
            F32AT(force, 0xF8) = 0.4f;
            F32AT(force, 0xFC) = 20;
            F32AT(force, 0x104) = 0.3f;
            *(BYTE *)(force + 0x270) = 1;
            if (!s->sound)
                s->sound = ((SoundSetFn)GAME(0xCCB60))(s->text ? s->text : "thmfrc_blt");
            if (s->sound && *(int *)s->sound > 0)
                PTRAT(force, 0x1B8) = (BYTE *)s->sound;
            list[0] = object;
            ((SceneAddFn)GAME(0x5A420))(scene, list, 0);
            break;
        }
        case OP_POWER:
        {
            /* a power of the game's for nothing: its cost in the table stands at 0 while it is used (the game itself changes the
               number there while it casts: FUN_100249a10) */
            static const struct { DWORD table; int rows; DWORD fn; } domains[] = {{0x2E89D0, 16, 0x1E5B90}, {0x2EC220, 11, 0x249A10}, {0x2F1030, 2, 0x28F9E0}, {0x2ED010, 4, 0x258110}};
            DWORD id = (DWORD)s->a | (DWORD)s->b << 16;
            int d = (id >> 8 & 0xFF) == 1 ? 0 : (id >> 8 & 0xFF) == 2 ? 1 : (id >> 8 & 0xFF) == 4 ? 2 : (id >> 8 & 0xFF) == 6 ? 3 : -1, i;
            if (d >= 0)
                for (i = 0; i < domains[d].rows; i++)
                {
                    BYTE *row = GAME(domains[d].table + i * 32);
                    if (U32AT(row, 0) == id)
                    {
                        float cost = F32AT(row, 8);
                        int done;
                        F32AT(row, 8) = 0;
                        done = ((DispatchFn)GAME(domains[d].fn))(id, j->who);
                        F32AT(row, 8) = cost;
                        Log("ability power %X -> %d", id, done);
                        break;
                    }
                }
            break;
        }
        case OP_SOUND:
            if (!s->sound && s->text)
                s->sound = ((SoundSetFn)GAME(0xCCB60))(s->text);
            if (s->sound && *(int *)s->sound > 0 && PTRAT(GAME(MIXER), 0))
                ((SoundFn)GAME(0xCD390))(PTRAT(GAME(MIXER), 0), s->sound, j->at, s->a, s->b, 0);
            break;
        case OP_TEXT:
            if (s->text)
                ((NarratorFn)GAME(0x1C2D60))(s->text, 0);
            break;
        case OP_SPAWN:
        {
            /* as «Summon Demon» makes its demon (FUN_1002579d0): the character of the game's list of actors by its name, a number of its own in
               the base, the place, and the wish is given to the thread that makes characters */
            Run *r = (Run *)j->run;
            BYTE *scene = SceneOf(j->who), *wish = LevelGoes() ? NULL : ((BYTE *(*)(const char *))GAME(0x132430))(s->text);
            float x, z;
            if (LevelGoes())
                break;
            if (!wish)
            {
                Log("ability no actor %s", s->text ? s->text : "");
                break;
            }
            ((void (*)(void *, DWORD, BYTE *))GAME(0x1B9FA0))(PTRAT(GAME(ACTORS), 0), 0, PTRAT(wish, 0));
            memcpy(wish + 0xC, j->at, 12);
            x = F32AT(j->who, 0xAB4) - j->at[0];
            z = F32AT(j->who, 0xABC) - j->at[2];
            F32AT(wish, 0x18) = atan2f(x, z);
            PTRAT(wish, 0x5C) = ((BYTE * (*)(void *, float *)) PTRAT(scene, 0x1D10))(PTRAT(scene, 0x1D18), (float *)(wish + 0xC));
            /* 0x400 — the character is put into the level by the game itself, 0x100 — the wish is thrown away after (FUN_10025bd50); its record keeps
               the number of its level, as Derrin's at the start (FUN_100125f50) */
            U32AT(wish, 0x6C) = 0x500;
            r->record = PTRAT(wish, 0);
            U32AT(r->record, 0x5C) = *(DWORD *)GAME(LOCALE);
            (*(void (**)(BYTE *))GAME(CREATE))(wish);
            break;
        }
        case OP_GIVE:
            /* into the bag, the window of the bag too when it is open (the pedestals of the game give their orbs back so, FUN_100110360) */
            ((void (*)(DWORD, DWORD))GAME(0x136630))(j->id, 0);
            break;
        case OP_ITEM:
        {
            /* a thing is put into the level as the game puts what is drawn out of the bag with the mouse (FUN_10011cf50, FUN_10011d1d0): made by
               the maker of the level's own things (FUN_10013fb60) in the world of the level, a body for the physics comes when it is put into the scene; a hand's breadth above the floor,
               it falls by itself */
            BYTE *scene = SceneOf(j->who), *object, *model, *body, *list[1];
            float *turn, angle = (float)(rand() % 628) / 100;
            object = ((BYTE * (*)(DWORD, DWORD, BYTE *)) GAME(0x11CEE0))(j->id, 0, PTRAT(PTRAT(j->who, 0x18), 0x130));
            model = object ? PTRAT(object, 0x138) : NULL;
            body = model ? PTRAT(model, 0x160) : NULL;
            if (!body || (U32AT(body, 0xC) & 0x10000000) == 0)
            {
                /* the game has the words «Game object has no physics» for it */
                Log("ability no thing %X %s", j->id, object ? "body" : "model");
                if (object)
                    ((void (*)(BYTE *, BYTE *, int))GAME(0x5BED0))(scene, object, 1);
                break;
            }
            turn = (float *)(object + 0x70);
            memset(turn, 0, 36);
            turn[0] = turn[8] = cosf(angle);
            turn[2] = -sinf(angle);
            turn[6] = sinf(angle);
            turn[4] = 1;
            memcpy(object + 0x94, j->at, 12);
            F32AT(object, 0x98) += 25;
            ((void (*)(BYTE *))GAME(0x11D0E0))(object);
            /* the first thing of a model has its body at once, and it is put into the world as the torch of the beginning is (FUN_100125e00);
               the next ones get theirs from the scene */
            if (PTRAT(object, 0x160))
                ((void (*)(BYTE *, BYTE *))GAME(0x80160))(object, PTRAT(scene, 0x1C28));
            list[0] = object;
            ((SceneAddFn)GAME(0x5A420))(scene, list, 0);
            body = PTRAT(object, 0x160);
            if (body)
                ((void (*)(BYTE *, int))GAME(0x8ADE0))(body, 0x100);
            Log("ability thing %X at %.0f %.0f %.0f", j->id, j->at[0], j->at[1], j->at[2]);
            break;
        }
        case OP_TAKE:
        {
            /* the window of the bag, when it is open, has the true list: it is read before and shown after (as FUN_100136bf0 does); 0x100 — what is
               in the hands is not taken */
            BYTE *window = ((BYTE * (*)(BYTE *)) GAME(0x132910))(j->who), *box = window ? PTRAT(window, 0x168) : NULL, *bag = PTRAT(j->who, 0x10A0) + 0xF0, *list;
            int n, i;
            if (box && box[0x21B])
                ((void (*)(BYTE *, BYTE *))GAME(0x109900))(box, bag);
            n = (int)U32AT(bag, 0);
            list = PTRAT(bag, 8);
            for (i = 0; i < n && (U32AT(list, i * 12) != j->id || (U32AT(list, i * 12 + 4) & 0x100)); i++)
                ;
            if (i < n)
            {
                memmove(list + i * 12, list + (i + 1) * 12, (n - 1 - i) * 12);
                U32AT(bag, 0) = n - 1;
                if (box)
                    ((void (*)(BYTE *, BYTE *))GAME(0x109CC0))(box, bag);
            }
            Log("ability take %X %s", j->id, i < n ? "yes" : "not there");
            break;
        }
        case OP_END:
        {
            /* a creature's turn (or a test): used as if by the player's key; what the hands do not go to keeps no mind busy */
            int done = OnUse(j->id, j->who);
            Ability *a = Find(j->id);
            Log("ability turn %X -> %d", j->id, done);
            if (done != 1 && a && !MoveByItself(a->by) && j->who != PTRAT(GAME(PLAYER), 0))
                Again(j->who, a);
            if ((done != 1 || !a || a->windup <= 0) && !(a && a->by == BY_HURT))
                Busy(j->who, 0);
            break;
        }
        }
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("ability fault main op=%d", j->op);
    }
    HeapFree(GetProcessHeap(), 0, j);
    return 0;
}

static void InMain(int op, BYTE *who, Step *step, DWORD id, const float *at, void *run)
{
    Job *j = (Job *)HeapAlloc(GetProcessHeap(), HEAP_ZERO_MEMORY, sizeof *j);
    if (!j)
        return;
    j->op = op;
    j->who = who;
    j->step = step;
    j->id = id;
    j->run = run;
    if (at)
        memcpy(j->at, at, 12);
    ((QueueFn)GAME(0x1A890))(GAME(MAIN_QUEUE), MainJob, j);
}

/* a leg or an arm flies: the game's own swing of an arm, a little higher (up to 0.9.67 it was «wh_axea», which is an axe that has struck: it clanged) */
void Swish(BYTE *who, const float at[3])
{
    static Step s;
    if (!s.text)
    {
        s.op = OP_SOUND;
        s.a = 0.45f;
        s.b = 1.15f;
        s.text = GameString("swingha", 7);
        s.text_length = 7;
    }
    InMain(OP_SOUND, who, &s, 0, at, NULL);
}

/* a leg has landed on his head: the game's own dull blow on a body, lower than usual, and his voice, as when a shock takes him (FUN_10017b100) */
void StruckDown(BYTE *him, const float at[3])
{
    static Step s;
    BYTE *voice = PTRAT(him, 0xF30);
    if (!s.text)
    {
        s.op = OP_SOUND;
        s.a = 1;
        s.b = 0.72f;
        s.text = GameString("hithbr", 6);
        s.text_length = 6;
    }
    InMain(OP_SOUND, him, &s, 0, at, NULL);
    if (Alive(him) && voice)
        ((VoiceFn)GAME(0x156100))(him, PTRAT(voice, 8) ? 1 : 2, 0.45f + 0.2f * rand() / RAND_MAX, 0.9f + 0.1f * rand() / RAND_MAX);
}

/* ------------------------------------------------------------------ the world's thread: the steps of an ability */

static void Script(BYTE *who, BYTE *target, Step *s)
{
    BYTE context[SCRIPT_CONTEXT_SIZE];
    BYTE *actors[2];
    if (!s->text)
        return;
    /* the context of the scripts of roles (FUN_1001bd210), with other two in it: as in the talks, Actor[0] — the one it is about (the
       target), Actor[1] — who used the ability; without a target he alone */
    memcpy(context, GAME(SCRIPT_CONTEXT), sizeof context);
    actors[0] = target ? target : who;
    actors[1] = who;
    *(int *)(context + 0x18) = target ? 2 : 1;
    *(BYTE ***)(context + 0x20) = actors;
    *(void **)(context + 0x30) = NULL;
    ((ScriptFn)GAME(0x1C51C0))(context, s->text, s->text_length);
}

/* everybody of the level, the player too: the scene's +0x320 — a zone for every cell of 6 m (+0x28) and the zones (+0x20, 0x54 bytes each), the
   first of a zone at +0x3C, the next at his +0x9A0 (the alarm of the game walks the same way, FUN_1001a02a0) */
int People(BYTE *scene, BYTE **out, int most)
{
    BYTE *graph = scene ? PTRAT(scene, 0x320) : NULL, *zones, seen[1024];
    int cells = scene ? (int)U32AT(scene, 0x2E8) * (int)U32AT(scene, 0x2EC) : 0, i, n = 0;
    int *table;
    if (!graph || cells <= 0 || cells > 1000000 || (table = (int *)PTRAT(graph, 0x28)) == NULL || (zones = PTRAT(graph, 0x20)) == NULL)
        return 0;
    memset(seen, 0, sizeof seen);
    for (i = 0; i < cells; i++)
    {
        int zone = table[i];
        BYTE *who;
        if (zone <= 0 || zone > 8192 || (seen[(zone - 1) >> 3] & 1 << ((zone - 1) & 7)))
            continue;
        seen[(zone - 1) >> 3] |= (BYTE)(1 << ((zone - 1) & 7));
        for (who = PTRAT(zones, (zone - 1) * 0x54 + 0x3C); who && n < most; who = PTRAT(who, 0x9A0))
            /* (not one who is on his way out of the level) */
            if (!(U32AT(who, 8) & 0x80000) && PTRAT(who, 0x10A0))
                out[n++] = who;
    }
    return n;
}

/* The same, and whoever stands in no zone: the dead a save has brought, for a zone is asked for only by one who is up (SEEN: 13 of the 14 dead of a level were nobody to the other games). They are among those the
   world steps all the same: *(player + 0x10E8), +0x10C how many, +0x110 the list */
int Everybody(BYTE *scene, BYTE **out, int most)
{
    BYTE *player = PTRAT(GAME(PLAYER), 0), *level = player ? PTRAT(player, 0x10E8) : NULL, **all = level ? (BYTE **)PTRAT(level, 0x110) : NULL;
    int count = all ? (int)U32AT(level, 0x10C) : 0, i, n = 0;
    if (!scene || count <= 0 || count > 4096 || SceneOf(player) != scene)
        return People(scene, out, most);
    for (i = 0; i < count && n < most; i++)
        if (all[i] && PTRAT(all[i], 0) == GAME(0x31B4C8) && !(U32AT(all[i], 8) & 0x80000) && PTRAT(all[i], 0x10A0))
            out[n++] = all[i];
    return n;
}

/* Whoever stands in the list of a zone and is not among those the world steps has been taken out of the level, and his memory goes to somebody else: from then on every walk over the lists — the
   game's minds look round by them — would read rubbish (SEEN in a game together, 0.9.67: from a minute on a fault at every look round, everybody led anew each second). It can come so: one who is
   being taken away is stepped once more, and his mind puts him into the list again. He is taken out of the list as soon as that is seen */
void ZonesMend(BYTE *scene)
{
    static DWORD last;
    static BYTE *stepped[1024];
    BYTE *graph = scene ? PTRAT(scene, 0x320) : NULL, *player = PTRAT(GAME(PLAYER), 0), *world = player ? PTRAT(player, 0x4D0) : NULL, *zones, seen[1024], *all;
    int cells = scene ? (int)U32AT(scene, 0x2E8) * (int)U32AT(scene, 0x2EC) : 0, i, k, n, *table;
    if (GetTickCount() - last < 100)
        return;
    last = GetTickCount();
    if (!graph || !world || (world = PTRAT(world, 0xE0)) == NULL || cells <= 0 || cells > 1000000 || (table = (int *)PTRAT(graph, 0x28)) == NULL || (zones = PTRAT(graph, 0x20)) == NULL)
        return;
    n = (int)U32AT(world, 0x10C);
    all = PTRAT(world, 0x110);
    if (n <= 0 || n > 1024 || !all)
        return;
    memcpy(stepped, all, n * sizeof *stepped);
    memset(seen, 0, sizeof seen);
    for (i = 0; i < cells; i++)
    {
        int zone = table[i], count = 0;
        BYTE **link, *who;
        if (zone <= 0 || zone > 8192 || (seen[(zone - 1) >> 3] & 1 << ((zone - 1) & 7)))
            continue;
        seen[(zone - 1) >> 3] |= (BYTE)(1 << ((zone - 1) & 7));
        link = (BYTE **)(zones + (zone - 1) * 0x54 + 0x3C);
        while ((who = *link) != NULL && count++ < 1000)
        {
            BYTE *next = NULL;
            int kind = 0;
            for (k = 0; k < n && stepped[k] != who; k++)
                ;
            if (k < n)
            {
                link = (BYTE **)(who + 0x9A0);
                continue;
            }
            __try
            {
                next = PTRAT(who, 0x9A0);
                kind = PTRAT(who, 0) == GAME(0x31B4C8) && (!next || PTRAT(next, 0) == GAME(0x31B4C8));
            }
            __except (EXCEPTION_EXECUTE_HANDLER)
            {
            }
            *link = kind ? next : NULL;
            if (kind && next)
                PTRAT(next, 0x9A8) = link == (BYTE **)(zones + (zone - 1) * 0x54 + 0x3C) ? NULL : (BYTE *)link - 0x9A0;
            Log("zones: one who is gone stood in %d", zone);
        }
    }
}

/* everybody else so near to him, alive or not */
int PeopleNear(BYTE *who, float far_, BYTE **out, int most)
{
    static BYTE *all[1000];
    int n = People(SceneOf(who), all, 1000), i, k = 0;
    for (i = 0; i < n && k < most; i++)
        if (all[i] != who && fabsf(F32AT(all[i], 0x2C4) - F32AT(who, 0x2C4)) < far_ && fabsf(F32AT(all[i], 0x2CC) - F32AT(who, 0x2CC)) < far_ &&
            fabsf(F32AT(all[i], 0x2C8) - F32AT(who, 0x2C8)) < 250)
            out[k++] = all[i];
    return k;
}

/* whom a blow of his is for: the one he fights, or an enemy, near enough and before him (turn — how far aside, radians); who stands goes before who lies */
BYTE *FoeBefore(BYTE *who, float far_, float turn)
{
    static BYTE *all[1000];
    BYTE *best = NULL, *his = PTRAT(who, 0xE38);
    float score = 1e9f, look = atan2f(F32AT(who, 0xA48), F32AT(who, 0xA50));
    int n = People(SceneOf(who), all, 1000), i;
    for (i = 0; i < n; i++)
    {
        BYTE *other = all[i];
        float x = F32AT(other, 0x2C4) - F32AT(who, 0x2C4), z = F32AT(other, 0x2CC) - F32AT(who, 0x2CC), d = sqrtf(x * x + z * z), a;
        if (other == who || !Alive(other) || d > far_ || fabsf(F32AT(other, 0x2C8) - F32AT(who, 0x2C8)) > 150)
            continue;
        a = fabsf(atan2f(x, z) - look);
        if (a > 3.14159265f)
            a = 6.28318531f - a;
        if (a > turn || (other != his && !Hostile(who, other)))
            continue;
        d += a * 60 + (other == his ? 0 : 40) + (U32AT(other, 0xDF4) & 0x200 ? 100 : 0);
        if (d < score)
        {
            score = d;
            best = other;
        }
    }
    return best;
}

/* the player strikes somebody who is nobody's enemy yet: the nearest one before him who stands and is no friend */
BYTE *StrangerBefore(BYTE *who, float far_, float turn)
{
    static BYTE *all[1000];
    FeelingFn feeling = (FeelingFn)GAME(0xA9C80);
    BYTE *best = NULL;
    float score = 1e9f, look = atan2f(F32AT(who, 0xA48), F32AT(who, 0xA50));
    int n = People(SceneOf(who), all, 1000), i;
    for (i = 0; i < n; i++)
    {
        BYTE *other = all[i];
        float x = F32AT(other, 0x2C4) - F32AT(who, 0x2C4), z = F32AT(other, 0x2CC) - F32AT(who, 0x2CC), d = sqrtf(x * x + z * z), a = fabsf(Wrap(atan2f(x, z) - look));
        if (other == who || !Alive(other) || (U32AT(other, 0xDF4) & 0x200) || d > far_ || a > turn || fabsf(F32AT(other, 0x2C8) - F32AT(who, 0x2C8)) > 150 || d + a * 60 >= score)
            continue;
        if (feeling(who, other) > 0.5f || feeling(other, who) > 0.5f)
            continue;
        score = d + a * 60;
        best = other;
    }
    return best;
}

BYTE *FriendBefore(BYTE *who, float far_, float turn)
{
    static BYTE *all[1000];
    BYTE *best = NULL;
    float score = 1e9f, look = atan2f(F32AT(who, 0xA48), F32AT(who, 0xA50));
    int n = NetWanted() ? People(SceneOf(who), all, 1000) : 0, i;
    for (i = 0; i < n; i++)
        if (all[i] != who && NetNameOf(all[i]) && Alive(all[i]))
        {
            float x = F32AT(all[i], 0x2C4) - F32AT(who, 0x2C4), z = F32AT(all[i], 0x2CC) - F32AT(who, 0x2CC), d = sqrtf(x * x + z * z), a = fabsf(atan2f(x, z) - look);
            if (a > 3.14159265f)
                a = 6.28318531f - a;
            if (d <= far_ && a <= turn && d + a * 60 < score)
            {
                score = d + a * 60;
                best = all[i];
            }
        }
    return best;
}

/* how near somebody's body is to a place, by the ground: his feet, his chest (one who lies takes the room between them) */
static float Room(BYTE *who, const float at[3])
{
    float best = 1e9f;
    int i;
    for (i = 0; i < 3; i++)
    {
        float x = i < 2 ? F32AT(who, i ? 0xAB4 : 0xADC) : (F32AT(who, 0xAB4) + F32AT(who, 0xADC)) / 2, z = i < 2 ? F32AT(who, i ? 0xABC : 0xAE4) : (F32AT(who, 0xABC) + F32AT(who, 0xAE4)) / 2, d;
        x -= at[0];
        z -= at[2];
        d = sqrtf(x * x + z * z);
        if (d < best)
            best = d;
    }
    return best;
}

/* somebody else's body within so much of a place, seen by him or not: two bodies in one another are torn apart by the physics */
static int Taken(BYTE *who, const float at[3], float around)
{
    static BYTE *all[1000];
    int n = People(SceneOf(who), all, 1000), i;
    for (i = 0; i < n; i++)
        if (all[i] != who && fabsf(F32AT(all[i], 0xAE0) - at[1]) < 250 && Room(all[i], at) < around)
            return 1;
    return 0;
}

/* 1 — whoever stood at this place would stand in this body of the physics: by the box round it (its middle +0x210, half its size +0x230, both as the body itself sees them). What lies flat on the floor is in
   nobody's way */
int BodyAt(const BYTE *body, const float at[3])
{
    const float *rows = (const float *)(body + 0x2A0), *mid = (const float *)(body + 0x210), *half = (const float *)(body + 0x230);
    float x = F32AT(body, 0x250) - at[0], y = F32AT(body, 0x254) - at[1], z = F32AT(body, 0x258) - at[2], round_ = F32AT(body, 0x25C) + 35;
    int high, k;
    if (!(x * x + z * z < round_ * round_) || y > 185 + round_ || y < -round_)
        return 0;
    for (high = 55; high <= 145; high += 30)
    {
        x = at[0] - F32AT(body, 0x2C4);
        y = at[1] + high - F32AT(body, 0x2C8);
        z = at[2] - F32AT(body, 0x2CC);
        for (k = 0; k < 3 && fabsf(x * rows[k * 3] + y * rows[k * 3 + 1] + z * rows[k * 3 + 2] - mid[k]) < half[k] + 35; k++)
            ;
        if (k == 3)
            return 1;
    }
    return 0;
}

/* a barrel, a crate, a door stands there: the map of the ground knows only what is built. SEEN: the second guest to come into exanima02 was put into the barrel beside the entrance, was thrown down, and the crates flew */
static int Filled(const BYTE *who, const float at[3])
{
    const BYTE *world = PTRAT(who, 0x4D0);
    int n = world ? (int)U32AT(world, 0x60) : 0, i;
    for (i = 0; i < n && n < 100000; i++)
    {
        const BYTE *body = PTRAT(PTRAT(world, 0x68), (size_t)i * 8);
        /* (people are asked for by themselves: Taken) */
        if (body && !(U32AT(body, 8) & 0x800) && PTRAT(body, 0) != GAME(0x31B688) && PTRAT(body, 0) != GAME(0x31B4C8) && BodyAt(body, at))
            return 1;
    }
    return 0;
}

/* 1 — whoever was put there would stand in a way out of the level, or within what an alarm guards, or half a metre from it. The triggers of a room (FUN_1000aa540, in every step of a character): +0x290 how many, +0x298
   they; of one of them the box from +0x20 on, +0x180 its number in the base, there +0x10: 0x100 — it is one, 0x20 — a way out, 2 — an alarm, 0x10 — a script. SEEN: a guest who came in beside the others crossed the
   border of the way back, and all of them were led where they had come from */
static int Leads(BYTE *scene, const BYTE *who, const float at[3])
{
    float hips[3];
    const BYTE *rooms[2];
    int r, i;
    hips[0] = at[0];
    hips[1] = at[1] + 100;
    hips[2] = at[2];
    rooms[0] = PTRAT(PTRAT(who, 0x18), 0x130);
    rooms[1] = ((BYTE * (*)(void *, float *)) PTRAT(scene, 0x1D10))(PTRAT(scene, 0x1D18), hips);
    for (r = 0; r < 2; r++)
    {
        int n = rooms[r] && (!r || rooms[1] != rooms[0]) ? (int)U32AT(rooms[r], 0x290) : 0;
        for (i = 0; i < n && n < 10000; i++)
        {
            const BYTE *it = PTRAT(PTRAT(rooms[r], 0x298), (size_t)i * 8), *part;
            if (!it || ((float (*)(const float *, const BYTE *))GAME(0x7A6D0))(hips, it + 0x20) > 50 * 50)
                continue;
            part = ((BYTE * (*)(DWORD, DWORD)) GAME(0x1041B0))(U32AT(it, 0x180), 0x8000AC07);
            if (part && (U32AT(part, 0x10) & 0xF00) == 0x100 && (U32AT(part, 0x10) & 0xFF) != 0x10 && (U32AT(part, 0x10) & 0x22))
                return 1;
        }
    }
    return 0;
}

/* the scene's map of the ground (research/evidence/walk_height_report.md): columns of 30 cm, in each two floors one over another by steps of 10 cm.
   The game's own functions do not look whether a place is on it */
static int OnMap(BYTE *map, const float at[3], DWORD *cell)
{
    int w = (int)U32AT(map, 0x10), h = (int)U32AT(map, 0x14);
    float k = F32AT(map, 0x1C), x = floorf(at[0] * k), z = floorf(at[2] * k);
    if (!(fabsf(x) < 1e6f && fabsf(z) < 1e6f))
        return 0;
    x += w / 2;
    z += h / 2;
    if (x < 1 || z < 1 || x > w - 2 || z > h - 2)
        return 0;
    *cell = (DWORD)((int)z * w + (int)x);
    return 1;
}

/* a place somebody can stand at, near this height: a floor, no wall or edge too near (the game's search for a place takes the same, FUN_1000c46a0);
   the height becomes the floor's */
static int Floor(BYTE *map, float at[3])
{
    DWORD cell;
    float base = F32AT(map, 0x30);
    int layer;
    if (!OnMap(map, at, &cell))
        return 0;
    layer = ((int (*)(BYTE *, __int64, int))GAME(0xC45C0))(map, cell, (int)((at[1] - base) * 0.1f));
    if (layer < 0 || PTRAT(map, 0xA8 + layer * 8)[cell] + PTRAT(map, 0xB8 + layer * 8)[cell] >= 0x50)
        return 0;
    at[1] = PTRAT(map, 0x98 + layer * 8)[cell * 2 + 1] * 10.0f + base;
    return 1;
}

/* the map of the ground of a scene; without one — the common (0x1000caf80; the pointer the game keeps in +0x49C200 stands only while a step is made) */
static BYTE *Ground(BYTE *scene)
{
    BYTE *nav = scene ? PTRAT(scene, 0x328) : NULL;
    return nav ? nav : PTRAT(GAME(0x4EE370), 0);
}

/* the floor of the map at a place, of its two the one the game's own walkers would take at this height; it may be too near a wall to go there. 0 — there is none, or nobody walks so high */
int FloorThere(BYTE *scene, float at[3])
{
    BYTE *map = Ground(scene);
    DWORD cell;
    int layer;
    if (!map || !OnMap(map, at, &cell))
        return 0;
    layer = ((int (*)(BYTE *, __int64, int))GAME(0xC45C0))(map, cell, (int)((at[1] - F32AT(map, 0x30)) * 0.1f));
    if (layer < 0)
        return 0;
    at[1] = PTRAT(map, 0x98 + layer * 8)[cell * 2 + 1] * 10.0f + F32AT(map, 0x30);
    return 1;
}

/* somebody stands at a place at once: as the game puts one who came out of a displacement (FUN_100254660) */
void StandThere(BYTE *who, const float at[3])
{
    float *from = (float *)(who + 0xADC);
    BYTE *body = PTRAT(who, 0x580), *ai = PTRAT(who, 0xD40), *level = PTRAT(who, 0x1000), *node = PTRAT(who, 0x18);
    if (!body || !ai || !level)
        return;
    Log("put %.0f %.0f %.0f -> %.0f %.0f %.0f who %u", from[0], from[1], from[2], at[0], at[1], at[2], (DWORD)(ULONG_PTR)who);
    memcpy(from, at, 12);
    memcpy(who + 0xA14, at, 12);
    ((void (*)(BYTE *))GAME(0x87870))(body);
    ((void (*)(BYTE *, BYTE *, int))GAME(0x171EC0))(who, who + 0x9F0, 0);
    ((void (*)(BYTE *))GAME(0x877E0))(PTRAT(body, 0x4D0));
    ((void (*)(BYTE *))GAME(0x1549B0))(who);
    ((void (*)(BYTE *))GAME(0x878D0))(body);
    /* his mind goes by the part of the level he is in: as after a ladder (FUN_1000b0f90) */
    PTRAT(ai, 0x60) = ((BYTE *(*)(BYTE *, BYTE *))GAME(0x1481E0))(PTRAT(level, 0x320), node);
    /* that has written the cell he stands in into his node, and the game takes somebody into another room when it finds that cell changed: it is forgotten again, as at an arrival (FUN_100120870).
       SEEN: whoever was put into another room stayed in the list of the old one, and was not drawn when that one was out of sight, till he had walked over a border of the cells, six metres apart */
    node[0x178] = node[0x179] = 0;
}

/* a place so far from another one, that way (a length of 1): somebody can stand there, and a straight way leads there from the other, a wall cuts it short (FUN_1000c7ab0) */
static int Aside(BYTE *map, const float there[3], float x, float z, float far_, float at[3])
{
    DWORD cell;
    float dx, dz;
    at[0] = there[0] + x * far_;
    at[1] = there[1];
    at[2] = there[2] + z * far_;
    if (!OnMap(map, at, &cell))
        return 0;
    ((char (*)(void *, const float *, float *))PTRAT(PTRAT(map, 0), 0x118))(map, there, at);
    dx = at[0] - there[0];
    dz = at[2] - there[2];
    return dx * dx + dz * dz > 75 * 75 && Floor(map, at) && fabsf(at[1] - there[1]) < 60;
}

/* somebody can stand there: a floor, no wall and no edge too near */
int RoomThere(BYTE *scene, float at[3])
{
    BYTE *map = Ground(scene);
    return map && Floor(map, at);
}

int AsideThere(BYTE *scene, const float there[3], float x, float z, float far_, float at[3])
{
    BYTE *map = Ground(scene);
    DWORD cell;
    return map && OnMap(map, there, &cell) && Aside(map, there, x, z, far_, at);
}

/* beside another: from the side he came from, or as little round the other as there is room for him, never on the other side of a wall */
static void Dash(BYTE *who, BYTE *to, float gap)
{
    static const float turns[] = {0, 0.6f, -0.6f, 1.2f, -1.2f, 2, -2, 3.1f};
    float *from = (float *)(who + 0xADC), *there = (float *)(to + 0xADC), at[3];
    float x = from[0] - there[0], z = from[2] - there[2], n = sqrtf(x * x + z * z);
    BYTE *nav = Ground(SceneOf(who));
    int i, found = 0;
    DWORD cell;
    if (n < 1 || !nav || !OnMap(nav, there, &cell))
        return;
    for (i = 0; i < 16 && !found; i++)
    {
        /* the second time round a little further off */
        float c = cosf(turns[i & 7]), s = sinf(turns[i & 7]);
        found = Aside(nav, there, (x * c - z * s) / n, (x * s + z * c) / n, gap * (i < 8 ? 1 : 1.6f), at) && !Taken(who, at, 75);
    }
    if (!found)
    {
        Log("ability no room to dash");
        return;
    }
    StandThere(who, at);
}

/* a place somebody can stand at, as near to the given one as there is (it may be in a wall, in a door, on a table): the place itself, then rings
   round it */
static int Near(BYTE *who, BYTE *scene, float at[3])
{
    BYTE *nav = Ground(scene);
    float to[3];
    int ring, i;
    if (!nav)
        return 0;
    for (ring = 0; ring < 6; ring++)
        for (i = 0; i < (ring ? 8 : 1); i++)
        {
            to[0] = at[0] + cosf(i * 0.785398f) * ring * 50;
            to[1] = at[1];
            to[2] = at[2] + sinf(i * 0.785398f) * ring * 50;
            if (Floor(nav, to) && fabsf(to[1] - at[1]) < 150 && !Taken(who, to, 75))
            {
                memcpy(at, to, 12);
                return 1;
            }
        }
    return 0;
}

/* so many centimetres before somebody's eyes, nearer when a wall is in the way */
static int Before(BYTE *who, float far_, float at[3])
{
    static const float turns[] = {0, 0.4f, -0.4f, 0.9f, -0.9f, 1.6f, -1.6f, 3.1f};
    BYTE *nav = Ground(SceneOf(who));
    float *from = (float *)(who + 0xADC), dir[3], dx, dz;
    int i;
    DWORD cell;
    if (!nav || !Away(who, who, dir) || !OnMap(nav, from, &cell))
        return 0;
    for (i = 0; i < 8; i++)
    {
        float c = cosf(turns[i]), s = sinf(turns[i]);
        at[0] = from[0] + (dir[0] * c - dir[2] * s) * far_;
        at[1] = from[1];
        at[2] = from[2] + (dir[0] * s + dir[2] * c) * far_;
        if (!OnMap(nav, at, &cell))
            continue;
        ((char (*)(void *, const float *, float *))PTRAT(PTRAT(nav, 0), 0x118))(nav, from, at);
        dx = at[0] - from[0];
        dz = at[2] - from[2];
        if (dx * dx + dz * dz > 100 * 100 && Floor(nav, at) && !Taken(who, at, 75))
            return 1;
    }
    return 0;
}

/* ------------------------------------------------------------------ a creature goes where an event sends it (0.9.54) */

/* Every mind has an occupation: a function it calls each step while nothing disturbs it (+0x8F8, its argument +0x900 — the mind; what it does now is
   at +0x8E8, +0x8F0), chosen by the scripts of its roles (FUN_1000b0120: stands, roams, sleeps, follows…). One who is sent gets ours. All the rest stays as
   it is: he sees, is startled, fights, runs away — and comes back to the occupation after it. The walking is the game's: its search for a way
   (FUN_1000b6740, one mind a step has the turn), its steps along it. Through the rooms he is led as by the game's own «search» (FUN_1000bd190): the graph
   of the rooms knows the passages and their doors, and a door that is not locked he opens as the game's creatures do */
#define MAX_GOINGS 64
enum { GO_PLANS = 1, GO_WALKS, GO_DOOR, GO_TURNS, GO_STAYS };
enum { TO_PLACE, TO_PLAYER, TO_THING, TO_HOME };

typedef struct
{
    BYTE *volatile who;       /* NULL — a free row */
    BYTE *whom;               /* he goes to somebody; NULL — to a place */
    LONG order;
    float at[3], aim[3], seen[3], best, turn;
    int gait, stays, turns, faces, blind, state, last, tries, planned;
    BYTE *eyes, *eyes_of;     /* what he judged others by before he was sent so that he minds nobody */
    int same;                 /* the place is in this room: near to it is near enough when something stands on it */
    int zone, link;           /* the room he plans from; the passage he goes to, -1 — straight to the place */
    DWORD shut;               /* passages of this room that did not open */
    DWORD again, since, looked, lost;
} Going;

static Going g_goings[MAX_GOINGS];
static volatile LONG g_orders;
static volatile LONG g_answers[256];      /* what has come of an order, by its number: the number · 4 + 1 — he came, + 2 — he did not */

static Going *GoingOf(BYTE *who)
{
    int i;
    for (i = 0; i < MAX_GOINGS; i++)
        if (g_goings[i].who == who)
            return &g_goings[i];
    return NULL;
}

/* what one thinks of another, in the mark of him (0x68 bytes): nothing — as the game has it for a golem that sleeps (FUN_1000b2160). It stands in the
   place where the golems have a judgement of their own (+0x9E0, its argument +0x9E8); a fight that goes on ends with it */
static void MindsNobody(void *of, BYTE *other, BYTE *mark)
{
    (void)of;
    (void)other;
    F32AT(mark, 0x10) = F32AT(mark, 0x1C) = F32AT(mark, 0x24) = F32AT(mark, 0x30) = 0;
}

static void SeesAgain(Going *g)
{
    BYTE *who = g->who, *ai = who ? PTRAT(who, 0xD40) : NULL;
    if (g->blind && ai && PTRAT(ai, 0x9E0) == (BYTE *)MindsNobody)
    {
        PTRAT(ai, 0x9E0) = g->eyes;
        PTRAT(ai, 0x9E8) = g->eyes_of;
    }
    g->blind = 0;
}

static void Answer(Going *g, int what)
{
    SeesAgain(g);
    if (g->order)
    {
        InterlockedExchange(&g_answers[g->order & 255], g->order * 4 + what);
        Log("event %s who %u", what == 1 ? "creature came" : "creature did not come", (DWORD)(ULONG_PTR)g->who);
    }
    g->order = 0;
}

/* by the ground */
static float Flat(BYTE *who, const float at[3])
{
    float x = F32AT(who, 0xADC) - at[0], z = F32AT(who, 0xAE4) - at[2];
    return sqrtf(x * x + z * z);
}

/* the middle of a cell of the graph of rooms */
static void CellAt(BYTE *graph, int cell, float at[2])
{
    int w = (int)U32AT(graph, 0x10), h = (int)U32AT(graph, 0x14);
    at[0] = (cell % w - w / 2 + 0.5f) * 600;
    at[1] = (cell / w - h / 2 + 0.5f) * 600;
}

/* a passage of a room: where it goes, its cells on both sides, its door (NULL — none) */
static int Passage(BYTE *graph, int zone, int link, int cells[2], BYTE **door)
{
    BYTE *z = PTRAT(graph, 0x20) + zone * 0x54, *links = PTRAT(z, 0x1C), *doors = PTRAT(z, 0x24);
    int most = (int)U32AT(graph, 0x10) * (int)U32AT(graph, 0x14);
    if (!links || link < 0 || link >= (int)U32AT(z, 0x18))
        return -1;
    cells[0] = (int)U32AT(links, link * 8);
    cells[1] = (int)U32AT(links, link * 8 + 4);
    *door = doors ? PTRAT(doors, link * 8) : NULL;
    if (cells[0] < 0 || cells[1] < 0 || cells[0] >= most || cells[1] >= most)
        return -1;
    return ((int *)PTRAT(graph, 0x28))[cells[1]] - 1;
}

/* how far a door is open, 0…1; from 0.7 on the game's own creatures go through */
static int Ajar(BYTE *door)
{
    return ((float (*)(BYTE *))GAME(0x149120))(door) > 0.7f;
}

/* the first passage of the shortest way through the rooms, -1 — there is none. A locked door (+0x604) is a wall, one that is only shut is as good as
   five metres more */
#define MAX_ZONES 1024
static int Route(BYTE *graph, int from, int to, BYTE *who, DWORD shut)
{
    float cost[MAX_ZONES], x[MAX_ZONES], z[MAX_ZONES];
    short first[MAX_ZONES];
    BYTE done[MAX_ZONES];
    int n = (int)U32AT(graph, 0x1C), i, k;
    if (n <= 0 || n > MAX_ZONES || from < 0 || to < 0 || from >= n || to >= n)
        return -1;
    for (i = 0; i < n; i++)
    {
        cost[i] = 1e9f;
        first[i] = -1;
        done[i] = 0;
    }
    cost[from] = 0;
    x[from] = F32AT(who, 0xADC);
    z[from] = F32AT(who, 0xAE4);
    for (k = 0; k < n; k++)
    {
        int u = -1, links;
        for (i = 0; i < n; i++)
            if (!done[i] && cost[i] < 1e9f && (u < 0 || cost[i] < cost[u]))
                u = i;
        if (u < 0 || u == to)
            break;
        done[u] = 1;
        links = (int)U32AT(PTRAT(graph, 0x20) + u * 0x54, 0x18);
        for (i = 0; i < links && i < 256; i++)
        {
            int cells[2], v;
            BYTE *door;
            float a[2], b[2], way;
            v = Passage(graph, u, i, cells, &door);
            if (v < 0 || v >= n || done[v] || (u == from && i < 32 && (shut >> i & 1)) || (door && door[0x604]))
                continue;
            CellAt(graph, cells[0], a);
            CellAt(graph, cells[1], b);
            a[0] = (a[0] + b[0]) / 2;
            a[1] = (a[1] + b[1]) / 2;
            way = cost[u] + sqrtf((a[0] - x[u]) * (a[0] - x[u]) + (a[1] - z[u]) * (a[1] - z[u])) + (door && !Ajar(door) ? 500 : 0) + 1;
            if (way < cost[v])
            {
                cost[v] = way;
                x[v] = a[0];
                z[v] = a[1];
                first[v] = (short)(u == from ? i : first[u]);
            }
        }
    }
    return cost[to] < 1e9f ? first[to] : -1;
}

/* where he goes now: straight to the place when it is in this room or in the next one, else to the passage that leads there; to a shut door — up to it */
static void Aim(Going *g, BYTE *ai)
{
    BYTE *level = PTRAT(ai, 0x60), *graph = level ? PTRAT(level, 0x320) : NULL, *door = NULL;
    int zone = (int)U32AT(ai, 0x20), goal, link, next, cells[2];
    float a[2], b[2];
    if (zone != g->zone)
    {
        g->shut = 0;
        g->tries = 0;
    }
    g->zone = zone;
    g->link = -1;
    g->same = 1;
    memcpy(g->aim, g->at, 12);
    if (!graph || zone < 0)
        return;
    goal = ((int (*)(BYTE *, const float *))GAME(0x143000))(graph, g->at);
    g->same = goal < 0 || goal == zone;
    if (goal < 0 || goal == zone || (link = Route(graph, zone, goal, g->who, g->shut)) < 0)
        return;
    next = Passage(graph, zone, link, cells, &door);
    if (next == goal && (!door || Ajar(door)))
        return;
    CellAt(graph, cells[0], a);
    CellAt(graph, cells[1], b);
    g->link = link;
    if (door && !Ajar(door))
    {
        b[0] = a[0] + (b[0] - a[0]) * 0.25f;
        b[1] = a[1] + (b[1] - a[1]) * 0.25f;
    }
    g->aim[0] = b[0];
    g->aim[1] = F32AT(g->who, 0xAE0);
    g->aim[2] = b[1];
}

/* asked by the search for a way when his turn comes: as the game's own (FUN_1000b5e70) */
static void AimAsked(BYTE *ai)
{
    Going *g = GoingOf(PTRAT(ai, 0x28));
    if (!g)
        return;
    memcpy(ai + 0x110, g->aim, 12);
    U32AT(ai, 0x130) = g->link >= 0 ? 0x32 : 10;      /* so near to it the search is content: 10 — 30 cm */
    PTRAT(ai, 0x138) = GAME(0xAC1D0);
    PTRAT(ai, 0x140) = ai;
    U32AT(ai, 0x874) = 2;
    F32AT(ai, 0x150) = 150;
}

/* he is sent no more: the game chooses his occupation again, and he goes back to it (MindGoes) */
static void Released(Going *g, int came)
{
    Answer(g, came ? 1 : 2);
    InterlockedExchangePointer((void *volatile *)&g->who, NULL);
}

static void There(Going *g)
{
    if (!g->stays)
    {
        Released(g, 1);
        return;
    }
    Answer(g, 1);
    g->state = GO_STAYS;
}

static void Arrives(Going *g, BYTE *ai, DWORD now)
{
    float x = g->at[0] - F32AT(g->who, 0xADC), z = g->at[2] - F32AT(g->who, 0xAE4);
    if (ai[0x878])
        ((void (*)(BYTE *))GAME(0xAC020))(ai);
    /* «this is my place now»: where he stands and looks (+0x54) when he is idle */
    ((void (*)(BYTE *))GAME(0xB41D0))(ai);
    if (g->faces && x * x + z * z > 100)
    {
        /* he turns to what he has come to */
        g->turns = 1;
        g->turn = atan2f(x, z);
    }
    if (!g->turns)
    {
        There(g);
        return;
    }
    g->state = GO_TURNS;
    g->since = now;
}

/* he stands where he was sent and turns as he should; the game turns those who stand by thirds of a right angle */
static void Turns(Going *g, BYTE *ai, BYTE *who, DWORD now)
{
    float off = fabsf(atan2f(F32AT(who, 0xA48), F32AT(who, 0xA50)) - g->turn);
    F32AT(ai, 0x54) = g->turn;
    ((void (*)(BYTE *))GAME(0xB4420))(ai);
    if (off > 3.141593f)
        off = 6.283185f - off;
    if (off < 0.6f || now - g->since > 1500)
        There(g);
}

static void MindSteps(Going *g, BYTE *ai, BYTE *who, DWORD now)
{
    int walks = ai[0x878], zone = (int)U32AT(ai, 0x20);
    float far_ = Flat(who, g->at), close_ = g->whom ? 170.0f : 45.0f;
    if (now - g->looked > 400)
    {
        /* he has fought, lain, run meanwhile */
        g->state = GO_PLANS;
        g->tries = g->planned = 0;
        g->since = now;
        g->best = 1e9f;
        memcpy(g->seen, who + 0xADC, 12);
    }
    g->looked = now;
    if (U32AT(who, 0xDF4) & 0x200)
    {
        /* lies: he will get up */
        g->since = now;
        return;
    }
    if (g->whom)
    {
        const float *there = (float *)(g->whom + 0xADC);
        float x = there[0] - g->at[0], z = there[2] - g->at[2];
        if (x * x + z * z > 100 * 100)
        {
            memcpy(g->at, there, 12);
            g->planned = 0;
            if (g->state == GO_WALKS)
                g->state = GO_PLANS;
        }
    }
    U32AT(ai, 0x860) = g->last ? 0 : g->gait;
    if (far_ <= close_ && fabsf(F32AT(who, 0xAE0) - g->at[1]) < 250)
    {
        Arrives(g, ai, now);
        return;
    }
    /* he does not move for long though he should: another way */
    if (now - g->since > 2500)
    {
        if (Distance(g->seen, (float *)(who + 0xADC)) < 30 && g->state != GO_DOOR)
        {
            g->state = GO_PLANS;
            g->planned = 0;
            g->tries++;
        }
        g->since = now;
        memcpy(g->seen, who + 0xADC, 12);
    }
    if (g->tries > 6)
    {
        /* near enough when somebody or something stands on the place itself */
        if (far_ <= 200 && g->same)
            Arrives(g, ai, now);
        else
            Released(g, 0);
        return;
    }
    switch (g->state)
    {
    case GO_WALKS:
        if (walks)
        {
            /* in the next room, or the way is no longer free: another one is sought while he walks */
            if ((g->link >= 0 && zone != g->zone) || (ai[0x879] && now >= g->again))
            {
                g->state = GO_PLANS;
                g->planned = 0;
            }
            return;
        }
        if (g->link >= 0)
        {
            int cells[2];
            BYTE *door = NULL, *graph = PTRAT(PTRAT(ai, 0x60), 0x320);
            if (zone == g->zone && Passage(graph, zone, g->link, cells, &door) >= 0 && door && !Ajar(door))
            {
                g->state = GO_DOOR;
                g->lost = now;
                g->again = now;
                break;
            }
            if (zone == g->zone)
                g->tries++;
        }
        else
        {
            /* the last steps are made slowly: one who runs stops a metre before */
            if (far_ <= 220 && !g->last && g->gait > 0)
                g->last = 1;
            else if (far_ < g->best - 50)
            {
                g->best = far_;
                g->tries = 0;
            }
            else
                g->tries += far_ <= 200 ? 3 : 1;
        }
        g->state = GO_PLANS;
        g->planned = 0;
        /* fall through */
    case GO_PLANS:
        if (!walks)
            ((void (*)(BYTE *))GAME(0xB4420))(ai);
        if (now < g->again)
            return;
        if (!g->planned || zone != g->zone)
        {
            Aim(g, ai);
            g->planned = 1;
        }
        {
            struct { void (*fn)(BYTE *); BYTE *mind; } ask;
            ask.fn = AimAsked;
            ask.mind = ai;
            ai[0x87A] = 0;
            /* how far from the walls: as those who roam, then as the companion does, who goes through the narrowest */
            U32AT(ai, 0x128) = g->tries & 1 ? 0 : 4;
            if (!((char (*)(BYTE *, void *, int))GAME(0xB6740))(ai, &ask, 1))
                return;
        }
        if (g_told)
            Log("event going who %u room %d passage %d aim %.0f %.0f %.0f way %d of %d", (DWORD)(ULONG_PTR)who, g->zone, g->link, g->aim[0], g->aim[1], g->aim[2], ai[0x878], (int)U32AT(ai, 0x11C));
        g->planned = 0;
        g->again = now + 600;
        if (g->link < 0 && g->same && far_ <= 200)
        {
            /* the way ends where he stands: it does not get nearer (the place is at a wall, on a table, somebody stands on it) */
            int n = (int)U32AT(ai, 0x11C);
            if (!ai[0x878] || n < 1 || Flat(who, (float *)(PTRAT(ai, 0x120) + (n - 1) * 12)) < 45)
            {
                Arrives(g, ai, now);
                return;
            }
        }
        if (ai[0x878])
            g->state = GO_WALKS;
        else if (g->link >= 0 && zone == g->zone)
            /* he stands before the passage already */
            g->state = GO_WALKS;
        else
            g->tries += far_ <= 200 ? 3 : 1;
        break;
    case GO_DOOR:
    {
        int cells[2], next;
        BYTE *door = NULL, *graph = PTRAT(PTRAT(ai, 0x60), 0x320);
        ((void (*)(BYTE *))GAME(0xB4420))(ai);
        next = zone == g->zone ? Passage(graph, zone, g->link, cells, &door) : -1;
        g->since = now;
        if (next < 0 || !door || Ajar(door))
        {
            g->state = GO_PLANS;
            g->planned = 0;
            g->again = now;
            break;
        }
        if (now >= g->again && !door[0x604] && !(U32AT(door, 0x528) & 8))
        {
            ((void (*)(BYTE *))GAME(0x149170))(door);
            Log("event creature opens a door who %u", (DWORD)(ULONG_PTR)who);
            g->again = now + 1500;
        }
        if (now - g->lost > 9000 || door[0x604])
        {
            /* it does not open: another way round */
            if (g->link < 32)
                g->shut |= 1u << g->link;
            g->tries++;
            g->state = GO_PLANS;
            g->planned = 0;
            g->again = now;
        }
        break;
    }
    }
}

/* the occupation itself: called by the mind each step */
static void MindGoes(BYTE *ai)
{
    __try
    {
        BYTE *who = PTRAT(ai, 0x28);
        Going *g = GoingOf(who);
        if (!g)
        {
            /* the game chooses the occupation by his roles again (+0x5A, before the next step), and he goes back to it */
            if (PTRAT(ai, 0x8F8) != (BYTE *)MindGoes)
                ((void (*)(BYTE *))GAME(0xB0740))(ai);
            else
                ai[0x5A] = 1;
            return;
        }
        /* he has heard something and looks round */
        if (!g->blind && ((char (*)(BYTE *))GAME(0xB7060))(ai))
        {
            g->looked = SIM_NOW() - 1000;
            return;
        }
        if (g->state == GO_STAYS)
        {
            DWORD now = SIM_NOW();
            /* he has fought and come away from his post: back to it */
            if (now - g->looked > 400 && Flat(who, g->at) > 220)
                g->state = GO_PLANS;
            else
                ((void (*)(BYTE *))GAME(0xBDB20))(ai);
            g->looked = now;
            return;
        }
        U32AT(who, 0x109C) = 1;
        ((void (*)(BYTE *, int))GAME(0x179CF0))(who, 0x13);
        who[0x12F6] = 0;
        if (g->state == GO_TURNS)
            Turns(g, ai, who, SIM_NOW());
        else
            MindSteps(g, ai, who, SIM_NOW());
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Going *g = GoingOf(PTRAT(ai, 0x28));
        Log("event fault going");
        if (g)
            Released(g, 0);
    }
}

/* ours is his occupation; what he does now, if it is a fight, he does to the end */
static void Occupy(BYTE *ai)
{
    BYTE *was = PTRAT(ai, 0x8F8);
    if (was == (BYTE *)MindGoes)
        return;
    PTRAT(ai, 0x900) = ai;
    PTRAT(ai, 0x8F8) = (BYTE *)MindGoes;
    if (PTRAT(ai, 0x8E8) == was || !PTRAT(ai, 0x8E8))
    {
        PTRAT(ai, 0x8F0) = ai;
        PTRAT(ai, 0x8E8) = (BYTE *)MindGoes;
    }
}

/* the number of the order (Answer), 0 — he cannot go anywhere. flags: 1 — stays there, 2 — turns to the place when he is at it, 4 — minds nobody on
   the way: a fight he is in ends */
static LONG SendTo(BYTE *who, const float at[3], BYTE *whom, const float *turn, int gait, int flags)
{
    BYTE *ai = who ? PTRAT(who, 0xD40) : NULL, *player = PTRAT(GAME(PLAYER), 0);
    Going *g;
    LONG order;
    int i;
    if (!ai || who == player || who == PTRAT(GAME(POSSESSED), 0) || !Alive(who) || !PTRAT(ai, 0x8F8) || !PTRAT(ai, 0x60))
        return 0;
    if (g_told)
        Log("event sent who %u state %X %X flags %X mind %d occupation %llX now %llX", (DWORD)(ULONG_PTR)who, U32AT(who, 0xDF4), U32AT(who, 0xDF8), U32AT(who, 0x12A4), ai[0x59],
            (unsigned __int64)(PTRAT(ai, 0x8F8) - g_image), (unsigned __int64)(PTRAT(ai, 0x8E8) - g_image));
    if (ai[0x59])
    {
        /* a golem that sleeps till an alarm wakes as from one; without the crystal of power it cannot */
        ((void (*)(BYTE *))GAME(0x19FF90))(ai);
        if (ai[0x59])
            return 0;
    }
    if (PTRAT(ai, 0x8F8) == GAME(0xBDBD0) || PTRAT(ai, 0x8E8) == GAME(0xBDBD0))
    {
        /* asleep (it is an occupation too): as when he wakes by himself (FUN_1000b37e0) — the role of a sleeper goes, he gets up */
        ((void (*)(BYTE *, DWORD))GAME(0x1BB300))(PTRAT(who, 0x10A0), 0x2C);
        ((void (*)(BYTE *, int))GAME(0x156A90))(who, 0);
    }
    g = GoingOf(who);
    if (g)
    {
        Answer(g, 2);
        InterlockedExchangePointer((void *volatile *)&g->who, NULL);
    }
    else
        for (i = 0; i < MAX_GOINGS && !g; i++)
            if (!g_goings[i].who)
                g = &g_goings[i];
    if (!g)
        return 0;
    memset(g, 0, sizeof *g);
    order = InterlockedIncrement(&g_orders);
    g->order = order;
    memcpy(g->at, at, 12);
    g->whom = whom;
    g->gait = gait < 0 ? 0 : gait > 2 ? 2 : gait;
    g->stays = flags & 1;
    g->faces = flags >> 1 & 1;
    if (turn)
    {
        g->turns = 1;
        g->turn = *turn;
    }
    g->zone = -2;
    g->link = -1;
    g->state = GO_PLANS;
    if (flags & 4)
    {
        g->eyes = PTRAT(ai, 0x9E0);
        g->eyes_of = PTRAT(ai, 0x9E8);
        PTRAT(ai, 0x9E8) = ai;
        PTRAT(ai, 0x9E0) = (BYTE *)MindsNobody;
        g->blind = 1;
        /* whom he fights, whom he flees from (+0x99C — 4) */
        PTRAT(who, 0xE38) = NULL;
        PTRAT(ai, 0x778) = NULL;
        U32AT(ai, 0x99C) = 0;
    }
    InterlockedExchangePointer((void *volatile *)&g->who, who);
    Occupy(ai);
    return order;
}

/* for the checks of the kit: the rooms and the passages as they are read here */
static void TellRooms(BYTE *scene)
{
    BYTE *graph = scene ? PTRAT(scene, 0x320) : NULL;
    int n = graph ? (int)U32AT(graph, 0x1C) : 0, i, k;
    Log("event rooms %d of %d x %d", n, graph ? (int)U32AT(graph, 0x10) : 0, graph ? (int)U32AT(graph, 0x14) : 0);
    for (i = 0; i < n && i < MAX_ZONES; i++)
        for (k = 0; k < (int)U32AT(PTRAT(graph, 0x20) + i * 0x54, 0x18) && k < 256; k++)
        {
            int cells[2], to;
            BYTE *door;
            float a[2], b[2];
            to = Passage(graph, i, k, cells, &door);
            if (to < 0)
                continue;
            CellAt(graph, cells[0], a);
            CellAt(graph, cells[1], b);
            Log("event passage %d.%d -> %d (%.0f %.0f) (%.0f %.0f) %s", i, k, to, a[0], a[1], b[0], b[1], !door ? "open" : door[0x604] ? "locked" : Ajar(door) ? "door open" : "door shut");
        }
}

/* before every step of the world: the scripts of the roles may have given one who is sent another occupation; the dead go nowhere */
static void Goings(void)
{
    int i;
    for (i = 0; i < MAX_GOINGS; i++)
    {
        Going *g = &g_goings[i];
        BYTE *who = g->who, *ai = who ? PTRAT(who, 0xD40) : NULL;
        if (!who)
            continue;
        if (!Alive(who) || !ai)
            Released(g, 0);
        else
            Occupy(ai);
    }
}

/* the number of a creature or an object comes as two halves: a fraction does not hold all of its 32 bits */
/* whether somebody has a thing in the bag, in a bag of the bag too, the window open or not: what the game's scripts and alarms ask («HasItem») */
static int Carries(BYTE *who, DWORD thing)
{
    return ((char (*)(BYTE *, DWORD))GAME(0x1367D0))(who, thing) != 0;
}

/* how he holds his weapon (+0x1068): 0x10 — by one hand, 0x20 — by both, 0x30 — a pole, by both as well; 0 — he has none */
int HandsFull(BYTE *who)
{
    return (U32AT(who, 0x1068) & 0x30) >= 0x20;
}

/* nothing in the right hand (+0xE88), nothing in the left (+0xE90), no shield (+0xBF8) */
int HandsBare(BYTE *who)
{
    return !(U32AT(who, 0x1068) & 0x30) && !PTRAT(who, 0xE88) && !PTRAT(who, 0xE90) && !PTRAT(who, 0xBF8);
}

/* what a question answers */
static int Ask(Step *s, BYTE *who, BYTE **target)
{
    BYTE *on = s->who == 1 ? *target : who;
    switch (s->op)
    {
    case OP_TARGET:
        *target = FindTarget(who, (int)s->a, s->b, s->c);
        return *target != NULL;
    case OP_NEAR:
        return *target && Distance((float *)(who + 0xAB4), (float *)(*target + 0xAB4)) <= s->a;
    case OP_HEALTH:
        return on && Health(on) <= s->a * 0.01f;
    case OP_FOCUS:
        return F32AT(who, 0xD74) >= s->a * 0.01f;
    case OP_DOWN:
        return on && (U32AT(on, 0xDF4) & 0x200) != 0;
    case OP_ENEMY:
        return *target && *target != who && Hostile(who, *target);
    case OP_CHANCE:
        return rand() % 10000 < s->a * 100;
    case OP_ARMED:
        return (U32AT(who, 0x1068) & 0x30) != 0;
    case OP_PICK:
        /* a creature of the level by its number: is it alive */
        *target = Person(SceneOf(who), ID_OF(s), NULL);
        return Alive(*target);
    case OP_SWITCHED:
        return Switched(SceneOf(who), ID_OF(s)) == 1;
    case OP_HAS:
        return Carries(who, ID_OF(s));
    }
    return 0;
}

/* whether anything would come of it now: the questions it begins with are asked; when they lead to nothing but the end, it is not begun
   and costs nothing (nobody to jump to, the health is whole) */
static int Useful(int step, BYTE *who, BYTE *target, int depth)
{
    while (step >= 0 && depth++ < 32)
    {
        Step *s = &g_steps[step];
        if (s->op == OP_FILM && s->who == 0)
            return MotionFits(who, ID_OF(s), who != PTRAT(GAME(PLAYER), 0));
        if (s->op >= OP_PUSH)
            return 1;
        if (s->op == OP_CHANCE)
            return Useful(s->next, who, target, depth) || Useful(s->other, who, target, depth);
        step = Ask(s, who, &target) ? s->next : s->other;
    }
    return 0;
}

/* the way from the one to the other along the ground, one long; for himself — where he aims. 0 — they stand in one place */
static int Away(BYTE *who, BYTE *on, float dir[3])
{
    float aim[3], n;
    if (on != who)
        memcpy(aim, on + 0xAB4, 12);
    else
        AimOf(who, aim);
    dir[0] = aim[0] - F32AT(who, 0xAB4);
    dir[1] = 0;
    dir[2] = aim[2] - F32AT(who, 0xABC);
    n = sqrtf(dir[0] * dir[0] + dir[2] * dir[2]);
    if (n < 0.01f)
        return 0;
    dir[0] /= n;
    dir[2] /= n;
    return 1;
}

/* where something is to appear: f above 0 — so many centimetres before his eyes, below — where the target stands or lies, 0 — the place c, d, e */
static int Where(Run *r, Step *s, float at[3])
{
    if (s->f > 0)
        return Before(r->who, s->f, at);
    if (s->f < 0)
    {
        if (!r->target)
            return 0;
        memcpy(at, r->target + 0xADC, 12);
        return 1;
    }
    at[0] = s->c;
    at[1] = s->d;
    at[2] = s->e;
    return 1;
}

static Run *NewRun(Ability *a, BYTE *who, int worlds);

/* how much of a blow of a movement comes through the hands he holds before him, 0…1 (1 — he does not, or it is not a blow) */
static float Shut(const Run *r, BYTE *on) { return r->branch && on != r->who ? MoveShields(on, r->who) : 1; }

/* 1 — go on at once, 0 — wait for the next tick; r->step < 0 — done */
static int DoStep(Run *r)
{
    Step weaker;
    Step *s = &g_steps[r->step];
    BYTE *on = s->who == 1 ? r->target : r->who;
    DWORD now = SIM_NOW();
    if (s->op > OP_END && s->op < OP_PUSH)
    {
        int yes = Ask(s, r->who, &r->target);
        if (g_told)
            Log("ability %X step %d op %d %s", r->what->identity, r->step - r->what->first, s->op, yes ? "yes" : "no");
        r->step = yes ? s->next : s->other;
        return 1;
    }
    if (g_told && !r->waits)
        Log("ability %X step %d op %d%s", r->what->identity, r->step - r->what->first, s->op, on || s->who == 0 ? "" : " nobody");
    if (s->op >= OP_PUSH && s->op < OP_WAIT && !on)
    {
        /* an effect on a target that was not found */
        r->step = s->next;
        return 1;
    }
    /* a blow of a series has a part of the strength the blocks say; behind his hands less of it comes through — there where he is counted (Weaker) */
    if (r->branch && r->power != 1 && (s->op == OP_HURT || s->op == OP_PUSH || s->op == OP_SHOCK))
    {
        weaker = *s;
        weaker.a *= r->power;
        if (s->op == OP_HURT)
            weaker.b *= r->power;
        s = &weaker;
    }
    if (on != r->who && s->op >= OP_PUSH && s->op < OP_WAIT && s->op != OP_SOUND && s->op != OP_TEXT)
    {
        float n[6];
        n[0] = s->a;
        n[1] = s->b;
        n[2] = s->c;
        n[3] = s->d;
        n[4] = s->e;
        n[5] = s->f;
        if (NetStep(on, s->op, n, s->text))
        {
            r->step = s->next;
            return 1;
        }
    }
    switch (s->op)
    {
    case OP_PUSH:
    {
        float dir[3];
        /* (who has just been struck off his feet makes no step) */
        if (!Away(r->who, on, dir) || MotionFelled(on))
            break;
        if (s->a < 0)
        {
            dir[0] = -dir[0];
            dir[2] = -dir[2];
        }
        /* a — % of the longest step the push can make of him (+0xFD0): the game cuts anything stronger to it */
        ((PushFn)GAME(0x158870))(on, dir, fabsf(s->a) * 0.005f * F32AT(on, 0xFD0) * Shut(r, on), 0);
        break;
    }
    case OP_SHOCK:
    {
        /* a — how much of the vigour it takes, % of the full; he staggers off two metres along the way and falls */
        float dir[3];
        if (Away(r->who, on, dir))
            ((ShockFn)GAME(0x17B100))(on, dir, F32AT(on, 0x103C) * s->a * 0.01f);
        break;
    }
    case OP_GUARD:
        /* (what holds his hands before him is eck_moves.c: this block is only read) */
        break;
    case OP_HURT:
        /* a — of the vigour, b — of the health, % of the full (the game takes a tenth of the blunt and a fifth of the cut);
           c — may it die of it, or only fall senseless */
        ((HurtFn)GAME(0x159700))(on, F32AT(on, 0x103C) * s->a * 0.1f * Shut(r, on), F32AT(on, 0x103C) * s->b * 0.05f * Shut(r, on), s->c > 0);
        break;
    case OP_HEAL:
    {
        /* +0xD5C — health (red), +0x103C — the most of it; +0xD58 — vigour (yellow), never above the health */
        float most = F32AT(on, 0x103C), h = F32AT(on, 0xD5C) + most * s->a * 0.01f, v;
        if (!Alive(on))
            break;
        if (h > most)
            h = most;
        v = F32AT(on, 0xD58) + most * s->b * 0.01f;
        if (v > h)
            v = h;
        F32AT(on, 0xD5C) = h;
        F32AT(on, 0xD58) = v;
        break;
    }
    case OP_REFOCUS:
    {
        float f = F32AT(on, 0xD74) + s->a * 0.01f, most = F32AT(on, 0xD78);
        F32AT(on, 0xD74) = f > most ? most : f < 0 ? 0 : f;
        break;
    }
    case OP_PROJECTILE:
    case OP_POWER:
    case OP_TEXT:
        InMain(s->op, r->who, s, r->what->identity, NULL, NULL);
        break;
    case OP_SOUND:
        InMain(OP_SOUND, on, s, 0, (float *)(on + 0xAB4), NULL);
        break;
    case OP_SLOW:
        /* a — so many times slower, b — for so many seconds of the player's own time, c — the heart beats */
        TimeSlow(s->a, s->b, s->c > 0);
        break;
    case OP_WEATHER:
    {
        /* a — clouds, b — rain, c — fog, metres, d — wind, e — it comes in so many seconds */
        Sky to;
        memset(&to, 0, sizeof to);
        to.clouds = s->a;
        to.rain = s->b;
        to.fog = s->c;
        to.wind = s->d;
        SkyTo(&to, SKY_WEATHER, s->e, 0);
        break;
    }
    case OP_HOUR:
    {
        /* a — the part of the day, b — it comes in so many seconds */
        Sky to;
        memset(&to, 0, sizeof to);
        to.time = s->a;
        to.fog = 300;
        SkyTo(&to, SKY_TIME, s->b, 0);
        break;
    }
    case OP_TRADE:
        /* the target sells: his window opens when he can trade now (eck_trade.c) */
        TradeAsk(on);
        break;
    case OP_SIGNAL:
        /* as a lever gives it (FUN_10014b630): c — 1 open, light; 0 shut, put out; -1 the other way round */
        ((void (*)(BYTE *, DWORD, DWORD, int))GAME(0x14A3E0))(SceneOf(r->who), ID_OF(s), 0, (int)s->c);
        break;
    case OP_SPAWN:
    {
        if (!r->waits)
        {
            float at[3];
            if (!Where(r, s, at) || (s->f <= 0 && !Near(r->who, SceneOf(r->who), at)))
            {
                Log("ability no room for %s", s->text ? s->text : "");
                r->target = NULL;
                break;
            }
            r->record = NULL;
            r->waits = 1;
            r->began = now;
            InMain(OP_SPAWN, r->who, s, 0, at, r);
            r->until = now + 60;
            return 0;
        }
        r->target = r->record ? Person(SceneOf(r->who), 0, r->record) : NULL;
        if (!r->target && now - r->began < 5000)
        {
            r->until = now + 60;
            return 0;
        }
        r->waits = 0;
        Log("ability actor %s", r->target ? "came" : "did not come");
        break;
    }
    case OP_CALL:
        Called(ID_OF(s), r->who, r->target, now);
        break;
    case OP_GIVE:
    case OP_TAKE:
        InMain(s->op, r->who, s, ID_OF(s), NULL, NULL);
        break;
    case OP_MOVE:
    {
        float at[3];
        at[0] = s->c;
        at[1] = s->d;
        at[2] = s->e;
        if (Near(on, SceneOf(on), at))
            StandThere(on, at);
        else
            Log("ability no room to move");
        break;
    }
    case OP_LEVEL:
    {
        /* as an exit of a level (FUN_1000aa540): a — the number of the level, b — of the passage; out of a possessed body first */
        DWORD *way = NULL;
        if (PTRAT(GAME(POSSESSED), 0))
        {
            ((void (*)(BYTE *))GAME(0x1E5AD0))(PTRAT(GAME(POSSESSED), 0));
            r->until = now + 500;
            return 0;
        }
        ((void (*)(DWORD **, __int64))GAME(0xED70))(&way, 12);
        way[0] = (DWORD)s->a;
        way[1] = (DWORD)s->b;
        way[2] = 0;
        ((QueueFn)GAME(0x1A890))(GAME(MAIN_QUEUE), (JobFn)GAME(0x1250E0), way);
        break;
    }
    case OP_ITEM:
    {
        float at[3];
        if (Where(r, s, at))
            InMain(OP_ITEM, r->who, s, ID_OF(s), at, NULL);
        else
            Log("ability no room for a thing");
        break;
    }
    case OP_REMOVE:
    {
        /* out of the level, as a thing that goes into the bag (FUN_100134ab0): the scene takes it away when nobody looks at it */
        BYTE *scene = SceneOf(r->who), *object = ((BYTE * (*)(BYTE *, DWORD)) GAME(0x101830))(scene, ID_OF(s));
        if (object)
            ((void (*)(BYTE *, BYTE *, int))GAME(0x5BED0))(scene, object, 1);
        Log("ability remove %X %s", ID_OF(s), object ? "yes" : "not there");
        break;
    }
    case OP_GO:
    {
        /* a — how he goes; b — 1: he stays there, 2: the next block does not wait for him, 4: he minds nobody on the way; f — where to: the place c, d, e, to the player, to the thing of
           the number c, d, home. Two ways out: he came, he did not */
        int flags = (int)s->b, to = (int)s->f, k;
        if (!r->waits)
        {
            BYTE *whom = NULL;
            const float *turn = NULL;
            float at[3];
            at[0] = s->c;
            at[1] = s->d;
            at[2] = s->e;
            k = r->target != NULL;
            if (to == TO_PLAYER)
            {
                whom = r->who;
                memcpy(at, whom + 0xADC, 12);
            }
            else if (to == TO_THING)
            {
                BYTE *object = ((BYTE * (*)(BYTE *, DWORD)) GAME(0x101830))(SceneOf(r->who), (DWORD)s->c | (DWORD)s->d << 16);
                if (object)
                    memcpy(at, object + 0x94, 12);
                else
                    k = 0;
            }
            else if (to == TO_HOME)
            {
                int i;
                for (i = 0; i < g_people_count && g_people[i].who != r->target; i++)
                    ;
                if (i < g_people_count)
                {
                    memcpy(at, g_people[i].home, 12);
                    turn = &g_people[i].turn;
                }
                else
                    k = 0;
            }
            r->order = k ? SendTo(r->target, at, whom, turn, (int)s->a, (flags & 5) | (to == TO_PLAYER || to == TO_THING ? 2 : 0)) : 0;
            Log("event creature %s to %.0f %.0f %.0f who %u", r->order ? "goes" : "cannot go", at[0], at[1], at[2], (DWORD)(ULONG_PTR)r->target);
            if (!r->order || (flags & 2))
            {
                r->step = r->order ? s->next : s->other;
                return 1;
            }
            r->waits = 1;
            r->until = now + 60;
            return 0;
        }
        k = g_answers[r->order & 255];
        if (k >> 2 != r->order)
        {
            r->until = now + 60;
            return 0;
        }
        r->waits = 0;
        r->step = (k & 3) == 1 ? s->next : s->other;
        return 1;
    }
    case OP_LEVER:
    {
        /* c — 1 «on», 0 «off», -1 the other way than it stands. The handle goes to its end by itself, and the game tells what the lever is for when it is
           there (FUN_10014b630) — as a lever with a clock goes back (FUN_10014b410) */
        BYTE *lever = Moves(SceneOf(r->who), ID_OF(s), LEVER);
        if (r->waits)
        {
            /* one with a spring is held till the game has told what it is for (+0x53C - the end it has told of) and a moment more, then let go: it goes
               back by itself */
            if (lever && now - r->began < 4000)
            {
                if (r->waits == 1 && fabsf(F32AT(lever, 0x53C) - F32AT(lever, 0x534)) < 0.1f)
                {
                    r->waits = 2;
                    r->began = now - 3600;
                }
                r->until = now + 30;
                return 0;
            }
            r->waits = 0;
            if (lever)
                lever[0x5C8] = 0;
            break;
        }
        Log("event lever %X %s", ID_OF(s), lever ? "goes" : "not there");
        if (lever)
        {
            DWORD flags = U32AT(lever, 0x580);
            int stands = fabsf(F32AT(lever, 0x53C) - F32AT(lever, 0x524) - F32AT(lever, 0x528)) < 0.1f, end = s->c < 0 ? !stands : (s->c > 0) != ((flags & 1) != 0);
            ((void (*)(BYTE *, int))GAME(0x8ADE0))(lever, 0x100);
            if (flags & 2)
            {
                /* the spring holds it at one end: pulled as by a hand */
                F32AT(lever, 0x534) = F32AT(lever, 0x524) + (flags & 1 ? 0 : F32AT(lever, 0x528));
                lever[0x5C8] = 1;
                r->waits = 1;
                r->began = now;
                r->until = now + 30;
                return 0;
            }
            U32AT(lever, 0x540) = (DWORD)end;
            lever[0x544] = 1;
        }
        break;
    }
    case OP_FILM:
    {
        /* a, b — the clip, c — how fast, % (eck_motions.c). Everybody its limb touches gets the blocks of «other» at once; those of «next» come when it is
           over — and do not when he was struck down before */
        BYTE *touched = NULL;
        float at[3], power = 1;
        int k;
        if (!r->waits)
        {
            r->order = MotionPlay(on, ID_OF(s), s->c * 0.01f, s->d == 1 || (s->d == 2 && r->mirrored));
            if (!r->order)
            {
                r->step = -1;
                return 1;
            }
            BodyWorked(on);
            r->waits = 1;
            r->until = now;
            return 0;
        }
        while ((k = MotionLook(r->order, &touched, at, &power)) == FILM_TOUCHED)
        {
            Run *b = s->other >= 0 ? NewRun(r->what, r->who, 1) : NULL;
            if (!b)
                continue;
            b->phase = 1;
            b->branch = 1;
            b->power = power;
            b->step = s->other;
            b->target = touched;
            InterlockedExchange((volatile LONG *)&b->used, 1);
        }
        if (k == FILM_PLAYS)
        {
            r->until = now;
            return 0;
        }
        r->waits = 0;
        if (k == FILM_BROKEN)
        {
            r->step = -1;
            return 1;
        }
        break;
    }
    case OP_SAVE:
        /* the game's own «CheckpointSave(1);»: for the player alone */
        Script(r->who, NULL, s);
        break;
    case OP_SCRIPT:
        Script(r->who, r->target, s);
        break;
    case OP_DASH:
        if (r->target && r->target != r->who)
            Dash(r->who, r->target, s->a > 40 ? s->a : 110);
        break;
    case OP_MOTION:
        ((MotionFn)GAME(0x179E40))(on, (int)s->a, r->what->identity);
        break;
    case OP_VOICE:
        ((VoiceFn)GAME(0x156100))(on, (int)s->a, s->b, s->c > 0 ? s->c : 1);
        break;
    case OP_BOOST:
        StartBoost(on, (int)s->a, s->b, (int)(s->c * 1000));
        break;
    case OP_WAIT:
        r->until = now + (DWORD)(s->a * 1000);
        r->step = s->next;
        return 0;
    case OP_REPEAT:
    {
        /* «other» — where from, a — how many times in all */
        int k;
        for (k = 0; k < 8 && r->left[k] && r->left_step[k] != r->step; k++)
            ;
        if (k == 8)
            break;
        if (!r->left[k])
        {
            r->left_step[k] = r->step;
            r->left[k] = (int)s->a;
        }
        if (--r->left[k] > 0)
        {
            r->step = s->other;
            return 1;
        }
        r->left[k] = 0;
        break;
    }
    default:
        r->step = -1;
        return 1;
    }
    r->step = s->next;
    return 1;
}

/* how long the movements of the hands last, milliseconds of the world (measured in the game: abilities_try.py --state); 35 and 38 are held */
static DWORD HandsTime(int motion)
{
    static const WORD times[] = {1610, 0, 910, 800, 0, 1590, 3400, 4000, 830};
    int i = motion - 34;
    return i < 0 || i >= (int)(sizeof times / sizeof times[0]) || times[i] == 0 ? 0x7FFFFFFF : times[i];
}

static int __fastcall OnCancel(void *data, int why)
{
    /* the game asks before it takes the hands away; as its own powers answer (FUN_1002487a0): a click (1), standing out of the
       fighting stance (8) and 0x20 do not disturb, walking (2), another movement (4), no more focus (0x80), a fall (0x100) do; 0x10 —
       a creature's mind finds the power of no use (it does not know ours) */
    Run *r = (Run *)data;
    if (why & 0x39)
        return 0;
    if (r->phase == 0 && why == 4 && SIM_NOW() - r->began + 120 >= HandsTime(r->what->motion))
    {
        /* the movement of the hands is over before the time for it: the ability works now (sooner - he began to walk) */
        r->finish = 1;
        return -1;
    }
    Log("ability %X disturbed %X", r->what->identity, why);
    if (r->phase == 0)
        r->cancel = 1;
    return -1;
}

static void Release(BYTE *who, Run *r)
{
    if (PTRAT(who, 0x1238) == (BYTE *)r)
    {
        PTRAT(who, 0x1230) = NULL;
        PTRAT(who, 0x1238) = NULL;
        U32AT(who, 0x1240) = 0;
    }
}

static void EndRun(Run *r)
{
    if (r->branch)
    {
        r->used = 0;
        return;
    }
    if (r->phase == 0 && r->what->windup > 0)
    {
        Release(r->who, r);
        Busy(r->who, 0);
    }
    if (r->what->kind == KIND_LASTING && r->what->upkeep > 0)
        F32AT(r->who, 0xD84) -= r->what->upkeep;
    r->used = 0;
}

/* the main thread starts what is used, the world's — what works by itself: each in its own half of the places (what a clip touches: the world's too) */
static Run *NewRun(Ability *a, BYTE *who, int worlds)
{
    int i = worlds ? MAX_RUNS / 2 : 0, end = i + MAX_RUNS / 2;
    for (; i < end; i++)
        if (!g_runs[i].used)
        {
            Run *r = &g_runs[i];
            memset(r, 0, sizeof *r);
            r->what = a;
            r->who = who;
            r->power = 1;
            r->scene = SceneOf(who);
            r->vmt = PTRAT(who, 0);
            r->step = a->count > 0 ? a->first : -1;
            r->phase = a->windup > 0 && a->kind != KIND_PASSIVE ? 0 : 1;
            r->began = r->last = SIM_NOW();
            return r;
        }
    return NULL;
}

static void Tick(Run *r)
{
    DWORD now = SIM_NOW(), passed = now - r->last;
    int steps = 0;
    r->last = now;
    if (!Alive(r->who) || r->cancel == 2)
    {
        Log("ability %X stopped", r->what->identity);
        EndRun(r);
        return;
    }
    if (r->phase == 0)
    {
        if (r->cancel)
        {
            Log("ability %X broken off", r->what->identity);
            EndRun(r);
            return;
        }
        /* the focus goes evenly while the hands move, as with the game's powers */
        if (passed > 0)
            ((FocusFn)GAME(0x17A640))(r->who, r->what->cost * passed / r->what->windup);
        if (now - r->began < (DWORD)r->what->windup && !r->finish)
            return;
        /* the poses of 35 and 38 are held until they are ended, the others end by themselves */
        if (PTRAT(r->who, 0x1238) == (BYTE *)r && (r->what->motion == 35 || r->what->motion == 38))
            ((MotionEndFn)GAME(0x179DE0))(r->who);
        Release(r->who, r);
        Busy(r->who, 0);
        r->phase = 1;
        Log("ability %X works", r->what->identity);
    }
    if (r->until > now)
        return;
    while (r->step >= 0 && steps++ < 256)
        if (!DoStep(r))
            break;
    if (r->step >= 0)
        return;
    if (r->what->kind == KIND_LASTING && r->what->count > 0 && !r->branch)
    {
        /* works on until it is stopped: its keeper has so much less focus meanwhile (+0xD84), as with the game's own */
        r->step = r->what->first;
        r->until = now + (r->what->period > 100 ? r->what->period : 100);
        memset(r->left, 0, sizeof r->left);
        return;
    }
    EndRun(r);
}

/* whether a character has learned a power: his record's list, +0x188 — how many, +0x190 — 16 bytes each, the key first, then what he knows of it: 0x1000 —
   learned (one that he still studies stands in the list too) */
BYTE *Studied(BYTE *who, DWORD identity)
{
    BYTE *record = PTRAT(who, 0x10A0), *list = record ? PTRAT(record, 0x190) : NULL;
    int n = record ? (int)U32AT(record, 0x188) : 0, k;
    for (k = 0; list && k < n && k < 1024; k++)
        if ((U32AT(list, k * 16) & OURS) == (identity & OURS))
            return list + k * 16;
    return NULL;
}

int Knows(BYTE *who, DWORD identity)
{
    BYTE *entry = Studied(who, identity);
    return entry && (U32AT(entry, 4) & 0x1000);
}

void Teach(BYTE *who, DWORD identity, DWORD what)
{
    BYTE *record = PTRAT(who, 0x10A0), *entry = Studied(who, identity);
    int n;
    if (!record)
        return;
    if (!entry)
    {
        n = (int)U32AT(record, 0x188);
        U32AT(record, 0x188) = n + 1;
        ((ReallocFn)GAME(0xEE10))(record + 0x190, (__int64)(n + 1) * 16);
        entry = PTRAT(record, 0x190) + n * 16;
        memset(entry, 0, 16);
        U32AT(entry, 0) = identity;
    }
    U32AT(entry, 4) = what;
}

int AbilityCount(void) { return g_count; }
Ability *AbilityAt(int i) { return &g_abilities[i]; }

const Step *AbilityStep(const Ability *a, int op)
{
    int i;
    for (i = a->first; i < a->first + a->count; i++)
        if (g_steps[i].op == op)
            return &g_steps[i];
    return NULL;
}

void AbilityBegin(BYTE *who, const Ability *a, DWORD marks) { InMain(OP_END, who, NULL, a->identity | marks, NULL, NULL); }

int CanAct(BYTE *who) { return ((CanCastFn)GAME(0x248FE0))(who) >= 0 && !(U32AT(who, 0xDF4) & 0x22); }

static void Grant(BYTE *player)
{
    /* learned and on the bar, as the game puts a new character's first powers (FUN_10012dba0) */
    BYTE *record = PTRAT(player, 0x10A0);
    int i;
    if (!record)
        return;
    for (i = 0; i < g_count; i++)
    {
        Ability *a = &g_abilities[i];
        if (a->grant <= 0 || a->grant > 10)
            continue;
        if (!Knows(player, a->identity))
            Teach(player, a->identity, a->move ? 0x1FFF : 0x5FFF);
        if (a->kind == KIND_PASSIVE || a->by != BY_BAR)
            continue;           /* it works by itself, or by the mouse: nothing for the bar */
        U32AT(record, 0x198 + (a->grant - 1) * 4) = a->identity | (U32AT(record, 0x198 + (a->grant - 1) * 4) & 0x100000);
        Log("ability %X given slot=%d", a->identity, a->grant);
    }
}

/* How long a creature rests from a move of its own (0.9.74, the user's point 66: «I use it whenever I can and pound everybody, they shall do it to me too»). Its combat skill (0…1, +0x1D8 of its mind:
   «Боевое умение») says it: a master is at it again like the player, as soon as it is ready and a breath later; who cannot fight takes his time. The game's own blows come in between — once a second
   whatever the skill is (measured: 42, 45, 41 in 45 seconds at 0, 50, 100). «creatures» — the longest rest; up to eight seconds (the kit wrote six by itself till then) — the common one. */
#define COMMON_REST 8000
static float Unskilled(BYTE *who)
{
    BYTE *ai = PTRAT(who, 0xD40);
    float skill = ai ? F32AT(ai, 0x1D8) : 0;
    return skill > 0 ? 1 - min(skill, 1) : 1;
}

static DWORD Rest(BYTE *who, const Ability *a)
{
    float most = a->creatures <= COMMON_REST ? 3400.0f : (float)a->creatures, least = a->creatures <= COMMON_REST ? 1100.0f : most * 0.4f;
    return a->cooldown + (DWORD)((least + (most - least) * Unskilled(who)) * (0.6f + 0.8f * rand() / RAND_MAX));
}

/* the foe lay or was rising a moment ago: the time he gets to stand */
static DWORD Breath(BYTE *who) { return (DWORD)((400 + 1900 * Unskilled(who)) * (0.7f + 0.6f * rand() / RAND_MAX)); }

static Turn *TurnOf(BYTE *who, Ability *a, DWORD now)
{
    Turn *t;
    int i;
    for (i = 0; i < g_turn_count; i++)
        if (g_turns[i].who == who && g_turns[i].what == a)
            return &g_turns[i];
    if (g_turn_count == MAX_TURNS)
        return NULL;
    /* the first time not at once: a while after he has met somebody */
    t = &g_turns[g_turn_count++];
    t->who = who;
    t->what = a;
    t->used = 0;
    t->was = -1;
    t->wish = 0;
    t->ready = now + Rest(who, a) / 2;
    return t;
}

static BYTE *g_left[MAX_LEFT];      /* who have come down on another side: the game raises them */
static struct { BYTE *foe; DWORD from; } g_aimed[16];

/* he is taken out of the level: no power of his goes on, none is for him, nobody is on the way to him */
void AbilitiesGone(const BYTE *who)
{
    int i;
    for (i = 0; i < MAX_RUNS; i++)
        if (g_runs[i].used && g_runs[i].who == who)
            g_runs[i].used = 0;
        else if (g_runs[i].used && g_runs[i].target == who)
            g_runs[i].cancel = 2;
    for (i = 0; i < MAX_BOOSTS; i++)
        if (g_boosts[i].used && g_boosts[i].who == who)
            g_boosts[i].used = 0;
    for (i = 0; i < MAX_GOINGS; i++)
        if (g_goings[i].who == who || g_goings[i].whom == who)
            memset(&g_goings[i], 0, sizeof g_goings[i]);
    for (i = 0; i < MAX_BEINGS; i++)
        if (g_specials[i].who == who)
            g_specials[i].who = NULL;
    for (i = g_turn_count - 1; i >= 0; i--)
        if (g_turns[i].who == who)
            g_turns[i] = g_turns[--g_turn_count];
    for (i = 0; i < g_people_count; i++)
        if (g_people[i].who == who)
            g_people[i].who = NULL;
    for (i = 0; i < MAX_LEFT; i++)
        if (g_left[i] == who)
            g_left[i] = NULL;
    for (i = 0; i < 16; i++)
        if (g_aimed[i].foe == who)
            g_aimed[i].foe = NULL;
}

int CreatureMay(BYTE *who, Ability *a, DWORD now)
{
    Turn *t = TurnOf(who, a, now);
    if (!t || a->creatures <= 0 || (t->used && (int)(t->ready - now) > 0))
        return 0;
    /* (who cannot fight seldom sees it coming; it is asked again at the next one) */
    if (rand() % 100 >= 75 - (int)(55 * Unskilled(who)))
    {
        t->used = 1;
        t->ready = now + 500;
        return 0;
    }
    t->used = 1;
    t->ready = now + Rest(who, a);
    return 1;
}

/* one who was knocked down and may rise (the state 0x300 — it begins while he still falls) has come down to the floor: an ability for that goes in the place
   of the game's movement */
static void Fallen(BYTE *who, Ability *a, DWORD now)
{
    static DWORD asked;
    static BYTE *whom;
    if (!(U32AT(who, 0xDF4) & 0x200))
    {
        int i;
        for (i = 0; i < MAX_LEFT; i++)
            if (g_left[i] == who)
                g_left[i] = NULL;
    }
    if (U32AT(who, 0xDF4) != 0x300 || (whom == who && now - asked < 250) || F32AT(who, 0xD74) < a->cost || (a->onehand && HandsFull(who)) || !MotionDown(who))
        return;
    /* (0.9.68) one that is only from the back leaves him to the game when he has come down on his belly or his side — for the whole of this fall: on his way up he turns over */
    if (a->back)
    {
        BYTE **free_ = NULL;
        int i;
        for (i = 0; i < MAX_LEFT; i++)
            if (g_left[i] == who)
                return;
            else if (!g_left[i])
                free_ = &g_left[i];
        if (!MotionOnBack(who))
        {
            if (free_)
                *free_ = who;
            return;
        }
    }
    if (who == PTRAT(GAME(PLAYER), 0))
    {
        if (now < a->ready)
            return;
    }
    else
    {
        Turn *t = TurnOf(who, a, now);
        if (!t || (now < t->ready && t->used))
            return;
        t->used = 1;
        t->ready = now + a->cooldown;
    }
    asked = now;
    whom = who;
    InMain(OP_END, who, NULL, a->identity, NULL, NULL);
}

/* he has just lost health, and little is left: an ability for that works by itself, whatever he does — no hands are needed for it */
static void Wounded(BYTE *who, Ability *a, DWORD now)
{
    Turn *t = TurnOf(who, a, now);
    float left = Health(who), was;
    if (!t)
        return;
    was = t->was;
    t->was = left;
    if (left >= was - 0.004f || left >= LITTLE_LEFT || F32AT(who, 0xD74) < a->cost || (a->onehand && HandsFull(who)))
        return;
    if (who == PTRAT(GAME(PLAYER), 0) ? now < a->ready : now < t->ready && t->used)
        return;
    t->used = 1;
    t->ready = now + a->cooldown;
    InMain(OP_END, who, NULL, a->identity, NULL, NULL);
}

/* a creature with abilities of ours on its bar (the powers of its record, +0x198, ten of them): those that work by themselves do, of the
   others it uses one in a fight when its time has come and something would come of it */
static void Creature(BYTE *who, DWORD now)
{
    BYTE *record = PTRAT(who, 0x10A0), *foe = PTRAT(who, 0xE38), *ai = PTRAT(who, 0xD40);
    Turn *due[10];
    int i, fights, n = 0, wishes = 0;
    if (!record || !ai || !Alive(who))
        return;
    fights = foe && Alive(foe);
    for (i = 0; i < 10; i++)
    {
        DWORD key = U32AT(record, 0x198 + i * 4);
        Ability *a = key ? Find(key) : NULL;
        Turn *t;
        Run *r;
        if (!a)
            continue;
        if (a->kind == KIND_PASSIVE)
        {
            if ((t = TurnOf(who, a, now)) != NULL && now >= t->ready)
            {
                t->ready = now + a->period;
                if ((r = NewRun(a, who, 1)) != NULL)
                    r->used = 1;
            }
            continue;
        }
        if (a->kind == KIND_LASTING && (r = Running(a, who)) != NULL)
        {
            /* it keeps it up as long as there is somebody to fight */
            if (!fights)
                r->cancel = 2;
            continue;
        }
        if (a->by == BY_FALL)
        {
            Fallen(who, a, now);
            continue;
        }
        if (a->by == BY_HURT)
        {
            Wounded(who, a, now);
            continue;
        }
        if (!fights || a->creatures <= 0 || MoveByItself(a->by) || ai[0x87D] || (U32AT(who, 0xDF4) & 0x320) || (a->onehand && HandsFull(who)) || (a->bare && !HandsBare(who)))
            continue;
        t = TurnOf(who, a, now);
        if (!t)
            continue;
        t->seen = now;
        /* one who has just got up gets a moment to stand */
        if ((U32AT(foe, 0xDF4) & 0x200) || MotionRises(foe))
        {
            DWORD breath = now + Breath(who);
            t->wish = 0;
            t->ready = (int)(breath - t->ready) > 0 ? breath : t->ready;
        }
        if (t->wish)
            wishes = 1;
        if (now < t->ready || t->wish)
            continue;
        if (F32AT(who, 0xD74) < a->cost)
        {
            t->ready = now + 400;
            continue;
        }
        due[n++] = t;
    }
    /* the time of one of them has come: he looks for the moment for it (Wishes). Of several it is now this one, now that: up to 0.9.76 it was the first on his bar */
    if (n > 0 && !wishes)
        due[rand() % n]->wish = now ? now : 1;
}

/* Every step of the world: who wants to use a move does it as soon as his hands are free and something would come of it. The game does not let one begin in the middle of a blow or on a run
   (FUN_100248fe0); up to 0.9.72 a creature asked once, was refused as often as not and waited for its whole rest again. For nine tenths of a second it begins no other blow meanwhile (OnHisBlow) */
#define HOLDS 900
#define GIVES_UP 2600
/* Several who fight one do it in turns: the next one's move at him begins so much later (or he would never stand up) */
#define IN_TURNS 1500

static int Aimed(BYTE *foe, DWORD now, int mark)
{
    static int next;
    int i;
    for (i = 0; i < 16; i++)
        if (g_aimed[i].foe == foe)
        {
            if (!mark)
                return now - g_aimed[i].from < IN_TURNS;
            g_aimed[i].from = now;
            return 1;
        }
    if (mark)
    {
        g_aimed[next].foe = foe;
        g_aimed[next].from = now;
        next = (next + 1) % 16;
    }
    return mark;
}

static void Wishes(DWORD now)
{
    DWORD breath;
    int i, k;
    for (i = 0; i < g_turn_count; i++)
    {
        Turn *t = &g_turns[i];
        Ability *a = t->what;
        BYTE *who = t->who, *foe;
        /* (one who is not seen any more may be gone: his place in the memory is another's) */
        if (!t->wish || now - t->seen > 400)
        {
            t->wish = 0;
            continue;
        }
        foe = PTRAT(who, 0xE38);
        if (now - t->wish > GIVES_UP || !Alive(who) || !foe || !Alive(foe) || (U32AT(who, 0xDF4) & 0x300))
        {
            t->wish = 0;
            t->ready = now + 200 + rand() % 400;
            continue;
        }
        if ((U32AT(who, 0xDF4) & 0x22) || PTRAT(who, 0xD40)[0x87D] || Aimed(foe, now, 0) || ((CanCastFn)GAME(0x248FE0))(who) < 0 || (a->kind == KIND_INSTANT && !Useful(a->first, who, NULL, 0)))
            continue;
        Aimed(foe, now, 1);
        t->wish = 0;
        t->ready = now + Rest(who, a);
        /* one who has several does not rain them down one after another: a breath, longer for who cannot fight */
        breath = now + 600 + Breath(who);
        for (k = 0; k < g_turn_count; k++)
            if (g_turns[k].who == who && !MoveByItself(g_turns[k].what->by) && (int)(breath - g_turns[k].ready) > 0)
                g_turns[k].ready = breath;
        Busy(who, 1);
        InMain(OP_END, who, NULL, a->identity, NULL, NULL);
    }
}

/* it has not come to it after all: again soon, not after the whole rest */
static void Again(BYTE *who, const Ability *a)
{
    int i;
    for (i = 0; i < g_turn_count; i++)
        if (g_turns[i].who == who && g_turns[i].what == a)
            g_turns[i].ready = SIM_NOW() + 250;
}

static void Creatures(BYTE *scene, BYTE *player, DWORD now)
{
    static BYTE *all[1000];
    int n = People(scene, all, 1000), i;
    for (i = 0; i < n; i++)
        if (all[i] != player)
            Creature(all[i], now);
}

/* ------------------------------------------------------------------ events of a level (0.9.53) */

/* somebody of the level by the number of his record (+0x124: the creature's template, the bit 31 — of the level's own base; it stays in the
   game's saves), or by the record itself */
static BYTE *Person(BYTE *scene, DWORD id, BYTE *record)
{
    BYTE *all[1000];
    int n = Everybody(scene, all, 1000), i;
    for (i = 0; i < n; i++)
    {
        BYTE *mine = PTRAT(all[i], 0x10A0);
        if (mine && (record ? mine == record : U32AT(mine, 0x124) == id))
            return all[i];
    }
    return NULL;
}

/* puts him so far from a place, where the floor is free, as near to that as there is room; 0 — there is none. first — which of the eight ways is tried first: several who come in at once, each in his own game, are
   not to choose the same place. For the network (eck_net.c) */
int StandBeside(BYTE *who, const float there[3], float far_, int first)
{
    static const float farther[] = {1, 0.7f, 1.5f, 1, 0.7f, 1.5f, 2.1f, 1};
    BYTE *scene = SceneOf(who);
    int i, k;
    /* First where a straight way leads to: a place at the same height may be the top of a parapet, with a chasm behind it (SEEN). Three times round for one as high as the other (the map counts by ten centimetres), then
       for any: SEEN in exanima05, whoever was put onto a stone 20 cm high slid off it and stumbled. (The last time it may be among things after all) */
    for (k = 0; k < 8; k++)
        for (i = first; i < first + 8; i++)
        {
            float at[3];
            if (AsideThere(scene, there, cosf(i * 0.785398f), sinf(i * 0.785398f), far_ * farther[k], at) && (k > 2 || fabsf(at[1] - there[1]) < 13) && !Taken(who, at, 75) && (k == 7 || !Filled(who, at)) &&
                !Leads(scene, who, at))
            {
                StandThere(who, at);
                return 1;
            }
        }
    for (i = 0; i < 8; i++)
    {
        float at[3];
        at[0] = there[0] + cosf(i * 0.785398f) * far_;
        at[1] = there[1];
        at[2] = there[2] + sinf(i * 0.785398f) * far_;
        if (Near(who, scene, at) && (at[0] - there[0]) * (at[0] - there[0]) + (at[2] - there[2]) * (at[2] - there[2]) > 100 * 100 && !Leads(scene, who, at))
        {
            StandThere(who, at);
            return 1;
        }
    }
    return 0;
}

/* 1 — the code this file calls is where it should be: also asked when there are no abilities */
int GamePlaces(void) { return PlacesRight(g_image, Places, sizeof Places / sizeof Places[0], "game"); }

/* the character of the level with this record */
BYTE *PersonOf(BYTE *scene, BYTE *record) { return Person(scene, 0, record); }
BYTE *PersonById(BYTE *scene, DWORD id) { return Person(scene, id, NULL); }

/* one effect of an ability of another player, on somebody this game counts (eck_net.c) */
void StepFrom(BYTE *who, BYTE *on, int op, const float *n, const char *text)
{
    static Ability nobodys;
    static int turn;
    /* the steps of the last sixteen stay: a job of the main thread may still look at one */
    int at = MAX_STEPS - 16 + (turn++ & 15);
    Step *s = &g_steps[at];
    Run r;
    if (op == STEP_THROWN)
    {
        MotionThrown(on, who, n);
        return;
    }
    if (op == STEP_WARNED)
    {
        MoveWarned(on, who, n);
        return;
    }
    if (g_step_count > MAX_STEPS - 16 || !(op == OP_PUSH || op == OP_SHOCK || op == OP_HURT || op == OP_HEAL || op == OP_REFOCUS || op == OP_SCRIPT || op == OP_MOTION || op == OP_VOICE || op == OP_BOOST))
        return;
    memset(s, 0, sizeof *s);
    s->op = op;
    s->who = 1;
    s->next = s->other = -1;
    s->a = n[0];
    s->b = n[1];
    s->c = n[2];
    s->d = n[3];
    s->e = n[4];
    s->f = n[5];
    if (text && text[0])
        s->text = GameString(text, (int)strlen(text));
    memset(&r, 0, sizeof r);
    r.used = 1;
    /* (what is told from another game is what a blow does: his hands before him count here too) */
    r.branch = 1;
    r.power = 1;
    r.what = &nobodys;
    r.who = who;
    r.target = on;
    r.scene = SceneOf(who);
    r.step = at;
    r.began = r.last = SIM_NOW();
    DoStep(&r);
}

/* what moves in a placed object, of this kind: a lever's handle; NULL — there is none */
static BYTE *Moves(BYTE *scene, DWORD ref, DWORD kind)
{
    BYTE *object = scene ? ((BYTE * (*)(BYTE *, DWORD)) GAME(0x101830))(scene, ref) : NULL;
    int n = object ? (int)U32AT(object, 0x118) : -1, i;
    for (i = 0; i <= n && i < 64; i++)
    {
        BYTE *node = PTRAT(PTRAT(object, 0x120), i * 8), *moves = node ? PTRAT(node, 0x160) : NULL;
        if (moves && PTRAT(moves, 0) == GAME(kind))
            return moves;
    }
    return NULL;
}

/* a door that stands open, a lever at its «on» end, a plate pressed — 1; the other way — 0; no such object in the level now — -1 */
static int Switched(BYTE *scene, DWORD ref)
{
    BYTE *object = scene ? ((BYTE * (*)(BYTE *, DWORD)) GAME(0x101830))(scene, ref) : NULL;
    int n = object ? (int)U32AT(object, 0x118) : -1, i, k;
    for (i = 0; i <= n && i < 64; i++)
    {
        BYTE *node = PTRAT(PTRAT(object, 0x120), i * 8), *moves = node ? PTRAT(node, 0x160) : NULL, *what = moves ? PTRAT(moves, 0) : NULL;
        if (what == GAME(DOOR))
        {
            /* a leaf on hinges: +0x5CC — its angle, +0x5C4 — the shut one; a sliding one (+0x5F8) has none: how far its handle (+0x504) is from where
               it was when the level began */
            if (!moves[0x5F8])
                return fabsf(F32AT(moves, 0x5CC) - F32AT(moves, 0x5C4)) > 0.1f;
            for (k = 0; k < g_place_count && g_places[k].ref != ref; k++)
                ;
            if (k == g_place_count)
            {
                if (k == 64)
                    return -1;
                g_places[g_place_count].ref = ref;
                memcpy(g_places[g_place_count++].at, moves + 0x504, 12);
            }
            return Distance(g_places[k].at, (float *)(moves + 0x504)) > 25;
        }
        if (what == GAME(LEVER))
            /* +0x524 — the angle of one end, +0x528 — the way to the other, +0x53C — the end it has told of last; the bit 1 turns them round */
            return (fabsf(F32AT(moves, 0x53C) - F32AT(moves, 0x524) - F32AT(moves, 0x528)) < 0.1f) != ((U32AT(moves, 0x580) & 1) != 0);
        if (what == GAME(PLATE))
            return U32AT(moves, 0x4F4) == 1;
    }
    return -1;
}

/* whether an event of ONCE_GAME has happened in this game */
static int Kept(DWORD key)
{
    LONG i;
    for (i = 0; i < g_kept_count && g_kept[i] != key; i++)
        ;
    return i < g_kept_count;
}

static void Happens(Rule *rule, BYTE *player, BYTE *whom, DWORD now)
{
    Run *r;
    if ((rule->once && rule->fired) || now < rule->ready || (rule->once == ONCE_GAME && Kept(rule->key)))
        return;
    r = NewRun(&rule->what, player, 1);
    if (!r)
        return;
    rule->fired = 1;
    rule->ready = now + rule->rest;
    if (rule->once == ONCE_GAME && g_kept_count < MAX_KEPT)
    {
        g_kept[g_kept_count] = rule->key;
        InterlockedIncrement(&g_kept_count);
    }
    Log("event %d happens kind=%d", (int)(rule - g_rules), rule->event);
    r->target = whom;
    r->used = 1;
}

/* a block of one event begins another: whoever was the target there is the target here */
static void Called(DWORD key, BYTE *player, BYTE *whom, DWORD now)
{
    int i;
    for (i = 0; i < g_rule_count; i++)
        if (g_rules[i].key == key && g_rules[i].locale == *(int *)GAME(LOCALE))
            Happens(&g_rules[i], player, whom, now);
}

/* --- what has happened once in a game goes with its save (eck_keep.c): how many, then their keys */

static int KeptWrite(DWORD *to)
{
    DWORD n = (DWORD)g_kept_count;
    to[0] = n;
    memcpy(to + 1, g_kept, n * 4);
    Log("events saved count=%u", n);
    return (int)n + 1;
}

static void KeptRead(const DWORD *from, int words)
{
    DWORD n = words > 0 ? min(from[0], (DWORD)min(words - 1, MAX_KEPT)) : 0;
    if (n)
        memcpy(g_kept, from + 1, n * 4);
    InterlockedExchange(&g_kept_count, (LONG)n);
    g_scene = NULL;
    Log("events read count=%u", n);
}

static void KeptAnew(void)
{
    InterlockedExchange(&g_kept_count, 0);
    g_scene = NULL;
    Log("events new game");
}

static const KeptPart KeptEvents = {"_eck_events", 0x31564545u /* EEV1 */, 1 + MAX_KEPT, KeptWrite, KeptRead, KeptAnew};

/* with other functions there the events of ONCE_GAME last as long as the visit */
static void KeepWithSaves(void)
{
    int i, any = 0;
    for (i = 0; i < g_rule_count; i++)
        any |= g_rules[i].once == ONCE_GAME;
    if (any && !KeepWith(&KeptEvents))
        Log("events not kept in saves");
}

/* a thing that strikes against something changes its speed at once: looked at before every step of the world. a — by how much, cm/s: gravity
   changes it by 12 a step */
static void Strikes(BYTE *scene, DWORD now)
{
    int k, i;
    for (k = 0; k < g_rule_count; k++)
    {
        Rule *rule = &g_rules[k];
        BYTE *object, *body;
        const float *at;
        float seconds = (now - rule->last_at) * 0.001f, change = 0;
        if (rule->event != EV_STRUCK || rule->locale != *(int *)GAME(LOCALE) || now == rule->last_at)
            continue;
        object = ((BYTE * (*)(BYTE *, DWORD)) GAME(0x101830))(scene, rule->id);
        /* the body the physics moves (+0x160) has its place at +0x2C4 after every step; the object's own matrix follows it a few times a second */
        body = object ? PTRAT(object, 0x160) : NULL;
        if (!body || (U32AT(body, 8) & 0x800))
        {
            /* the player's mouse holds it (the bit 0x800): it goes where the cursor goes */
            rule->steps = 0;
            continue;
        }
        at = (const float *)(body + 0x2C4);
        if (rule->steps > 0 && seconds < 0.2f)
        {
            for (i = 0; i < 3; i++)
            {
                float speed = (at[i] - rule->last[i]) / seconds;
                change += (speed - rule->speed[i]) * (speed - rule->speed[i]);
                rule->speed[i] = speed;
            }
            change = sqrtf(change);
            if (rule->steps > 1 && g_told && change > 60)
                Log("event %d speed changes by %.0f", k, change);
            if (rule->steps > 1 && change > rule->a)
                rule->struck = 1;
            rule->steps = 2;
        }
        else
            rule->steps = 1;
        memcpy(rule->last, at, 12);
        rule->last_at = now;
    }
}

/* --- creatures with numbers of their own */

static void Become(Special *s, BYTE *who, Being *b)
{
    const float *k = b->k;
    int g;
    s->being = b;
    F32AT(who, 0x103C) *= k[BE_HEALTH];
    F32AT(who, 0xD5C) *= k[BE_HEALTH];
    F32AT(who, 0xD58) *= k[BE_HEALTH];
    if (k[BE_SPEED] != 1 && PTRAT(who, 0x12C0))
    {
        WaterHandsOff(who);
        memcpy(s->speeds, PTRAT(who, 0x12C0) - 0x18, sizeof s->speeds);
        for (g = 0; g < 4; g++)
            s->speeds[6 + g * 5] *= k[BE_SPEED];
        PTRAT(who, 0x12C0) = (BYTE *)s->speeds + 0x18;
    }
    s->tempo = F32AT(who, 0xDCC) *= k[BE_TEMPO];
    F32AT(who, 0x998) *= k[BE_STRENGTH];
    if (k[BE_STRENGTH] < 1 || F32AT(who, 0x410) < 1.5f)
    {
        /* the game does not take more than 1.5 of the strength of the legs */
        float legs = F32AT(who, 0x410) * k[BE_STRENGTH];
        F32AT(who, 0x410) = legs > 1.5f ? 1.5f : legs;
    }
    F32AT(who, 0xB10) += k[BE_BALANCE];
    s->reach = F32AT(who, 0x990) *= k[BE_REACH];
    Log("being %X health %.3f vigour %.3f of %.3f speed %.2f tempo %.2f strength %.2f balance %.2f reach %.0f", b->id, F32AT(who, 0xD5C), F32AT(who, 0xD58), F32AT(who, 0x103C), PTRAT(who, 0x12C0) ? F32AT(PTRAT(who, 0x12C0), 0) : 0,
        F32AT(who, 0xDCC), F32AT(who, 0x998), F32AT(who, 0xB10), F32AT(who, 0x990));
    s->who = who;
}

static void Beings(BYTE *scene, BYTE *player)
{
    static BYTE *all[1000];
    int n = People(scene, all, 1000), locale = *(int *)GAME(LOCALE), i, k, m;
    for (i = 0; i < n; i++)
    {
        BYTE *who = all[i], *record = PTRAT(who, 0x10A0);
        Special *s = NULL, *free_ = NULL;
        if (who == player || !record || !Alive(who))
            continue;
        for (k = 0; k < MAX_BEINGS && !s; k++)
            if (g_specials[k].who == who)
                s = &g_specials[k];
            else if (!g_specials[k].who && !free_)
                free_ = &g_specials[k];
        if (!s)
        {
            for (k = 0; k < g_being_count && !(g_beings[k].locale == locale && g_beings[k].id == U32AT(record, 0x124)); k++)
                ;
            if (k < g_being_count && free_)
                Become(free_, who, &g_beings[k]);
            continue;
        }
        /* one who comes to himself has his quickness from the race again; another weapon has another reach (FUN_100152100) */
        for (m = 0; m < MAX_BOOSTS && !(g_boosts[m].used && g_boosts[m].who == who && g_boosts[m].what == 1); m++)
            ;
        if (m == MAX_BOOSTS && s->being->k[BE_TEMPO] != 1 && !(U32AT(who, 0xDF4) & 0x200) && fabsf(F32AT(who, 0xDCC) * s->being->k[BE_TEMPO] - s->tempo) < 0.02f)
            F32AT(who, 0xDCC) = s->tempo;
        if (F32AT(who, 0x990) != s->reach)
            s->reach = F32AT(who, 0x990) *= s->being->k[BE_REACH];
        if (g_told)
            Log("being %X at %.0f state %X fights %d health %.3f vigour %.3f of %.3f", s->being->id, Flat(who, (float *)(player + 0xADC)), U32AT(who, 0xDF4), PTRAT(who, 0xE38) == player, F32AT(who, 0xD5C), F32AT(who, 0xD58),
                F32AT(who, 0x103C));
    }
}

/* four times a second: what has become so since the last look. What is so already when the level begins (or a save of it is opened) is not an
   event: the dead lie dead, the door stood open */
static void Rules(BYTE *scene, BYTE *player, DWORD now)
{
    static BYTE *all[1000], *died[64];
    static LONG told;
    static short row[1000];
    BYTE *fights[16], *came[16];
    int locale = *(int *)GAME(LOCALE), n = People(scene, all, 1000), dead = 0, foes = 0, fight = 0, new_ones = 0, first = g_people_count == 0, i, k, m;
    LONG used = g_used_count;
    if (g_people_count == 0 && g_told)
        TellRooms(scene);
    if (g_people_count == 0)
        /* what the blocks ask of doors: where they stand now is remembered */
        for (i = 0; i < g_step_count; i++)
            if (g_steps[i].op == OP_SWITCHED)
                Switched(scene, ID_OF(&g_steps[i]));
    for (i = 0; i < n; i++)
    {
        int alive = Alive(all[i]);
        float health = Health(all[i]);
        for (k = 0; k < g_people_count && g_people[k].who != all[i]; k++)
            ;
        row[i] = (short)(k < 1000 ? k : -1);
        if (k == g_people_count)
        {
            if (k == 1000)
                continue;
            g_people[g_people_count++].who = all[i];
            g_people[k].dead = !alive;
            g_people[k].health = health;
            memcpy(g_people[k].home, all[i] + 0xADC, 12);
            g_people[k].turn = PTRAT(all[i], 0xD40) ? F32AT(PTRAT(all[i], 0xD40), 0x54) : 0;
            if (!first && all[i] != player && new_ones < 16)
                came[new_ones++] = all[i];
        }
        else if (!alive && !g_people[k].dead)
        {
            g_people[k].dead = 1;
            if (dead < 64)
                died[dead++] = all[i];
        }
        g_people[k].before = g_people[k].health;
        g_people[k].health = health;
        if (alive && all[i] != player && Hostile(player, all[i]))
            foes++;
        if (alive && all[i] != player && PTRAT(all[i], 0xE38) == player && fight < 16)
            fights[fight++] = all[i];
    }
    for (k = 0; k < g_rule_count; k++)
    {
        Rule *rule = &g_rules[k];
        BYTE *whom = NULL;
        int is = 0;
        if (rule->locale != locale)
            continue;
        switch (rule->event)
        {
        case EV_START:
            is = now - g_scene_began >= (DWORD)(rule->a * 1000);
            rule->known = 1;
            break;
        case EV_DIED:
            for (m = 0; m < dead; m++)
            {
                BYTE *record = PTRAT(died[m], 0x10A0);
                if (died[m] != player && (!rule->id || (record && U32AT(record, 0x124) == rule->id)))
                    Happens(rule, player, died[m], now);
            }
            continue;
        case EV_ALL_DEAD:
            is = foes == 0;
            break;
        case EV_HURT:
            if (rule->id)
            {
                /* a creature — this one, or anybody (all bits) — whose health has come down to it since the last look */
                for (m = 0; m < n; m++)
                {
                    BYTE *record = PTRAT(all[m], 0x10A0);
                    if (all[m] != player && row[m] >= 0 && Alive(all[m]) && (rule->id == 0xFFFFFFFF || (record && U32AT(record, 0x124) == rule->id)) &&
                        g_people[row[m]].before > rule->a * 0.01f && g_people[row[m]].health <= rule->a * 0.01f)
                        Happens(rule, player, all[m], now);
                }
                continue;
            }
            is = Health(player) <= rule->a * 0.01f;
            break;
        case EV_TOOK:
            is = Carries(player, rule->id);
            break;
        case EV_NEAR:
        {
            const float *at = rule->at;
            float x, z;
            if (rule->id)
            {
                whom = Person(scene, rule->id, NULL);
                if (!whom)
                    continue;
                at = (float *)(whom + 0xADC);
            }
            x = F32AT(player, 0xADC) - at[0];
            z = F32AT(player, 0xAE4) - at[2];
            is = x * x + z * z <= rule->a * rule->a && fabsf(F32AT(player, 0xAE0) - at[1]) < 250;
            break;
        }
        case EV_SWITCHED:
            /* a — which way is waited for: 1 — opened, on; 0 — shut, off */
            is = Switched(scene, rule->id);
            if (is < 0)
                continue;
            is = is == (rule->a > 0);
            break;
        case EV_USED:
            for (m = told > used - 16 ? told : used - 16; m < used; m++)
                if (m >= 0 && (!rule->id || g_used[m & 15] == rule->id || ((rule->id & 0xFF) > 16 && (g_used[m & 15] & OURS) == (rule->id & OURS))))
                    Happens(rule, player, NULL, now);
            continue;
        case EV_CALLED:
            /* only by a block of another event */
            continue;
        case EV_CAME:
            /* called by an event, by a power of the game */
            for (m = 0; m < new_ones; m++)
                Happens(rule, player, came[m], now);
            continue;
        case EV_REACHED:
            /* a creature nearer than a to the place: this one, or anybody of the level */
            for (m = 0; m < n && !is; m++)
            {
                BYTE *record = PTRAT(all[m], 0x10A0);
                if (all[m] != player && Alive(all[m]) && (!rule->id || (record && U32AT(record, 0x124) == rule->id)) && Flat(all[m], rule->at) <= rule->a &&
                    fabsf(F32AT(all[m], 0xAE0) - rule->at[1]) < 250)
                {
                    is = 1;
                    whom = all[m];
                }
            }
            break;
        case EV_STRUCK:
            if (rule->struck)
                Happens(rule, player, NULL, now);
            rule->struck = 0;
            continue;
        case EV_MOVED:
        {
            /* where the object stood when the level began; one that is not there any more was taken */
            BYTE *object = ((BYTE * (*)(BYTE *, DWORD)) GAME(0x101830))(scene, rule->id);
            if (!rule->placed)
            {
                if (!object)
                    continue;
                memcpy(rule->at, object + 0x94, 12);
                rule->placed = 1;
            }
            is = !object || Distance(rule->at, (float *)(object + 0x94)) > rule->a;
            break;
        }
        case EV_FIGHT:
            for (m = 0; m < fight && !is; m++)
            {
                BYTE *record = PTRAT(fights[m], 0x10A0);
                if (!rule->id || (record && U32AT(record, 0x124) == rule->id))
                {
                    is = 1;
                    whom = fights[m];
                }
            }
            break;
        }
        if (!rule->known)
            rule->was = is;
        rule->known = 1;
        if (is && !rule->was)
            Happens(rule, player, whom, now);
        rule->was = is;
    }
    told = used;
}

static char SimTick(void *data)
{
    (void)data;
    g_ticked = GetTickCount64();
    __try
    {
        BYTE *player = PTRAT(GAME(PLAYER), 0), *scene = player ? SceneOf(player) : NULL;
        DWORD now = SIM_NOW(), level = LevelNow(scene);
        static DWORD was;
        int i;
        if (scene != g_scene || level != was)
        {
            /* another level: whoever was in the old one is gone with it */
            was = level;
            memset(g_left, 0, sizeof g_left);
            for (i = 0; i < MAX_RUNS; i++)
                if (g_runs[i].used)
                {
                    if (g_runs[i].who == player && player)
                        EndRun(&g_runs[i]);
                    g_runs[i].used = 0;
                }
            for (i = 0; i < MAX_BOOSTS; i++)
                if (g_boosts[i].used)
                    EndBoost(&g_boosts[i], player && g_boosts[i].who == player);
            g_turn_count = 0;
            MovesForget();
            MotionsForget();
            memset(g_goings, 0, sizeof g_goings);
            memset(g_specials, 0, sizeof g_specials);
            g_scene = scene;
            g_scene_began = now;
            g_people_count = g_place_count = 0;
            for (i = 0; i < g_rule_count; i++)
            {
                g_rules[i].known = g_rules[i].was = g_rules[i].fired = g_rules[i].placed = g_rules[i].steps = g_rules[i].struck = 0;
                g_rules[i].ready = 0;
            }
        }
        if (player && scene)
        {
            /* the abilities are his own: another's body that he has taken gets none of them */
            BYTE *own = PTRAT(GAME(POSSESSED), 0) ? PTRAT(GAME(POSSESSED), 0) : player;
            if (g_granted != own)
            {
                if (!g_granted)
                    for (i = 0; i < g_tests; i++)
                        g_test_at[i] += now;
                g_granted = own;
                Grant(own);
                for (i = 0; i < g_count; i++)
                    g_abilities[i].ready = 0;
            }
            for (i = 0; i < g_tests; i++)
                if (g_test_id[i] && now >= g_test_at[i])
                {
                    InMain(OP_END, player, NULL, g_test_id[i], NULL, NULL);
                    g_test_id[i] = 0;
                }
            MovesStep(player, now);
            for (i = 0; i < g_count; i++)
            {
                Ability *a = &g_abilities[i];
                if (a->by == BY_FALL && Alive(player) && Knows(player, a->identity))
                    Fallen(player, a, now);
                if (a->by == BY_HURT && Alive(player) && Knows(player, a->identity))
                    Wounded(player, a, now);
                if (a->kind == KIND_PASSIVE && Alive(player) && now - a->tried >= (DWORD)a->period)
                {
                    Run *r;
                    a->tried = now;
                    if (!Knows(player, a->identity))
                        continue;
                    r = NewRun(a, player, 1);
                    if (r)
                        r->used = 1;
                }
            }
            /* not in the first second: the creatures of the level are still put into it by the thread that loads them, and one who is moved then
               is put in twice («Duplicate RBD grid insertion») */
            if (g_rule_count > 0 && !NetGuest() && now - g_scene_began >= 1000 && *(volatile DWORD *)GAME(IN_LEVEL))
            {
                Strikes(scene, now);
                if (now - g_ruled >= 250)
                {
                    g_ruled = now;
                    Rules(scene, player, now);
                }
            }
            if (g_being_count > 0 && !NetGuest() && now - g_scene_began >= 1000 && now - g_being_looked >= 250 && *(volatile DWORD *)GAME(IN_LEVEL))
            {
                g_being_looked = now;
                Beings(scene, player);
            }
            if (now - g_looked >= 250)
            {
                g_looked = now;
                for (i = 0; i < g_count && g_abilities[i].creatures <= 0 && g_abilities[i].kind != KIND_PASSIVE; i++)
                    ;
                if (i < g_count && !NetGuest())
                    Creatures(scene, player, now);
            }
            if (!NetGuest())
                Wishes(now);
            Goings();
            for (i = 0; i < MAX_BOOSTS; i++)
                if (g_boosts[i].used && now >= g_boosts[i].until)
                    EndBoost(&g_boosts[i], 1);
                else if (g_boosts[i].used && g_boosts[i].what == 0)
                    EaseBoost(&g_boosts[i], now);
            for (i = 0; i < MAX_RUNS; i++)
                if (g_runs[i].used)
                    Tick(&g_runs[i]);
        }
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        int i;
        Log("ability fault tick");
        for (i = 0; i < MAX_RUNS; i++)
            g_runs[i].used = 0;
    }
    /* again at the next step; an entry that stays would break the queue */
    ((QueueFn)GAME(0x1A890))(GAME(SIM_QUEUE), SimTick, NULL);
    return 0;
}

/* ------------------------------------------------------------------ the left button (which move it begins: eck_moves.c) */

/* in the place of two calls of the player's mind (FUN_1000c1cf0): his blow, and his mouse out of the fighting stance */
static void OnBlow(BYTE *mind)
{
    if (!MovesPress(PTRAT(mind, 0x28), SIM_NOW()))
        ((void (*)(BYTE *))GAME(0xAE9D0))(mind);
}

/* in the place of two calls of a creature's mind (FUN_1000b8440): its own next blow waits while it looks for the moment for a move of ours */
static int OnHisBlow(BYTE *mind)
{
    BYTE *who = PTRAT(mind, 0x28);
    DWORD now = SIM_NOW();
    int i;
    for (i = 0; i < g_turn_count; i++)
        if (g_turns[i].who == who && g_turns[i].wish && now - g_turns[i].wish < HOLDS)
            return 0;
    return ((int (*)(BYTE *))GAME(0xAE9D0))(mind);
}

static void OnPeace(BYTE *mind)
{
    if (!MovesPress(PTRAT(mind, 0x28), SIM_NOW()))
        ((void (*)(BYTE *))GAME(0xBFEA0))(mind);
}

/* ------------------------------------------------------------------ «use a power» */

static Ability *Find(DWORD key)
{
    int i;
    for (i = 0; i < g_count; i++)
        if ((g_abilities[i].identity & OURS) == (key & OURS))
            return &g_abilities[i];
    return NULL;
}

/* a lasting one that works now */
static Run *Running(Ability *a, BYTE *who)
{
    int i;
    for (i = 0; i < MAX_RUNS; i++)
        if (g_runs[i].used && g_runs[i].what == a && g_runs[i].who == who)
            return &g_runs[i];
    return NULL;
}

/* as the game's own: 1 — used, 2 — a lasting one stopped, 0 — busy, below 0 — cannot (the game plays its sound of failure) */
static int OnUse(DWORD key, BYTE *who)
{
    Ability *a = Find(key);
    BYTE *player = PTRAT(GAME(PLAYER), 0);
    DWORD now = SIM_NOW();
    Run *r;
    int can;
    if (!a || a->kind == KIND_PASSIVE)
        return -1;
    if (a->kind == KIND_LASTING && (r = Running(a, who)) != NULL)
    {
        r->cancel = 2;
        return 2;
    }
    if (who == player && now < a->ready)
    {
        Log("ability %X not ready %u ms", a->identity, a->ready - now);
        return -1;
    }
    if (a->onehand && HandsFull(who))
    {
        Log("ability %X not with a weapon for both hands", a->identity);
        return -1;
    }
    if (a->bare && !HandsBare(who))
    {
        Log("ability %X with empty hands only", a->identity);
        return -1;
    }
    if (F32AT(who, 0xD74) < a->cost)
    {
        Log("ability %X no focus %.3f of %.3f", a->identity, F32AT(who, 0xD74), a->cost);
        return -1;
    }
    if (a->by == BY_FALL || a->by == BY_PRONE)
    {
        /* the game's question is for one who stands */
        if ((U32AT(who, 0xDF4) & 0xA00) != 0x200)
            return -1;
    }
    else if (a->by == BY_KICKED)
    {
        /* (he may be walking: he ducks all the same) */
        if (!Alive(who) || (U32AT(who, 0xDF4) & 0xB22))
            return -1;
    }
    else if (a->by == BY_HURT)
    {
        if (!Alive(who))
            return -1;
    }
    else if ((can = ((CanCastFn)GAME(0x248FE0))(who)) < 0)
        return can;
    if (a->kind == KIND_INSTANT && !Useful(a->first, who, NULL, 0))
    {
        Log("ability %X of no use now", a->identity);
        return -1;
    }
    if (a->windup > 0 && !((MotionFn)GAME(0x179E40))(who, a->motion, a->identity))
        return 0;
    r = NewRun(a, who, 0);
    if (!r)
        return -1;
    r->mirrored = (key & KEY_MIRRORED) != 0;
    if (a->windup > 0)
    {
        PTRAT(who, 0x1230) = (BYTE *)OnCancel;
        PTRAT(who, 0x1238) = (BYTE *)r;
    }
    else if (a->cost > 0)
        F32AT(who, 0xD74) -= a->cost;
    if (a->kind == KIND_LASTING && a->upkeep > 0)
        F32AT(who, 0xD84) += a->upkeep;
    if (who == player)
        a->ready = now + a->windup + a->cooldown;
    Log("ability %X used", a->identity);
    /* last: from now on the world's thread takes it */
    InterlockedExchange((volatile LONG *)&r->used, 1);
    return 1;
}

static int UsePower(DWORD key, BYTE *who)
{
    int done = -1;
    __try
    {
        if (Find(key))
            done = OnUse(key, who);
        else
            switch (key & 0xFF00)
            {
            case 0x100: done = InAnyBody((DispatchFn)GAME(0x1E5B90), key, who); break;
            case 0x200: done = InAnyBody((DispatchFn)GAME(0x249A10), key, who); break;
            case 0x400: done = InAnyBody((DispatchFn)GAME(0x28F9E0), key, who); break;
            case 0x600: done = InAnyBody((DispatchFn)GAME(0x258110), key, who); break;
            }
        if (done == 1 && who == PTRAT(GAME(PLAYER), 0))
        {
            /* for the events: what the player has used */
            g_used[g_used_count & 15] = key & 0x0E0FFFFF;
            InterlockedIncrement(&g_used_count);
        }
    }
    __except (Find(key) ? EXCEPTION_EXECUTE_HANDLER : EXCEPTION_CONTINUE_SEARCH)
    {
        Log("ability fault use %X", key);
        return -1;
    }
    return done;
}

static int Reroute(DWORD call, BYTE *to)
{
    BYTE *at = GAME(call);
    DWORD old;
    if (at[0] != 0xE8 || !VirtualProtect(at, 5, PAGE_EXECUTE_READWRITE, &old))
    {
        Log("abilities off call=%lX", call);
        return 0;
    }
    *(int *)(at + 1) = (int)(to - (at + 5));
    VirtualProtect(at, 5, old, &old);
    FlushInstructionCache(GetCurrentProcess(), at, 5);
    return 1;
}

/* in the main thread, which is the one that uses powers: nobody runs the changed instructions meanwhile */
static char Hook(void *data)
{
    BYTE *page = (BYTE *)data;
    int i;
    DWORD old;
    /* mov rax, UsePower; jmp rax */
    page[0] = 0x48;
    page[1] = 0xB8;
    *(void **)(page + 2) = (void *)UsePower;
    page[10] = 0xFF;
    page[11] = 0xE0;
    memcpy(page + 16, page, 12);
    *(void **)(page + 18) = (void *)OnBlow;
    memcpy(page + 32, page, 12);
    *(void **)(page + 34) = (void *)OnPeace;
    memcpy(page + 48, page, 12);
    *(void **)(page + 50) = (void *)OnHisBlow;
    VirtualProtect(page, 0x1000, PAGE_EXECUTE_READ, &old);
    for (i = 0; i < (int)(sizeof Calls / sizeof Calls[0]); i++)
        if (!Reroute(Calls[i], page))
            return 0;
    if (MovesWanted() && (!Reroute(0xC2892, page + 16) || !Reroute(0xC2068, page + 32)))
        return 0;
    for (i = 0; i < g_count && (g_abilities[i].creatures <= 0 || MoveByItself(g_abilities[i].by)); i++)
        ;
    if (i < g_count && (!Reroute(0xBBBA4, page + 48) || !Reroute(0xBC0F0, page + 48)))
        return 0;
    InterlockedExchange(&g_hooked, 1);
    Log("abilities on count=%d steps=%d", g_count, g_step_count);
    if (g_rule_count > 0)
    {
        Log("events count=%d", g_rule_count);
        KeepWithSaves();
    }
    ((QueueFn)GAME(0x1A890))(GAME(SIM_QUEUE), SimTick, NULL);
    return 0;
}

/* called once from the module's thread, after its own places were found right */
int AbilitiesStart(BYTE *image, const wchar_t *dir)
{
    BYTE *page;
    if (!Load(dir) || !PlacesRight(image, Places, sizeof Places / sizeof Places[0], "abilities"))
        return 0;
    MotionsStart(image, dir);
    if (!QueuesReady())
    {
        Log("abilities off queues=none");
        return 0;
    }
    page = NearPage();
    if (!page)
    {
        Log("abilities off page=none");
        return 0;
    }
    srand((unsigned)GetTickCount64());
    ((QueueFn)GAME(0x1A890))(GAME(MAIN_QUEUE), Hook, page);
    return 1;
}

/* from the module's loop: the tick is put in again when a full queue lost it */
void AbilitiesWatch(void)
{
    static DWORD clock;
    static ULONGLONG moved;
    DWORD now;
    if (!g_hooked)
        return;
    now = SIM_NOW();
    if (now != clock)
    {
        clock = now;
        if (!moved)
            moved = GetTickCount64();
        if (GetTickCount64() - g_ticked > 3000 && GetTickCount64() - moved > 3000)
        {
            g_ticked = GetTickCount64();
            Log("abilities tick again");
            ((QueueFn)GAME(0x1A890))(GAME(SIM_QUEUE), SimTick, NULL);
        }
    }
    else
        moved = 0;
}
