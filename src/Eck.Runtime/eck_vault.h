/* The shape of the tops of the rooms (eck_ceiling.c), reckoned from what the level gives and nothing else: a tool of the kit (research/scripts/vault_host.c) takes the same text and looks for holes in the
 * tops of every level without the game. All lengths are centimetres */
#pragma once
#include <windows.h>

typedef struct { float p[3]; } Point;

/* What the tops of the rooms are made of, by the set of their walls: stones of the game's that go on in all directions, the first of them the level has; how many centimetres their picture is wide and
 * high on the walls; how much higher than the black the middle is, how steeply the top goes on rising in a wide room, and after how many centimetres it does. (In the gardens stand trees of 10 m, and the
 * ground goes up to the tops of their walls.) Course - one course of the stones in the picture, from its upper joint to the lower one: the band over the walls is one (0, 0 - it has no courses) */
#define KINDS 11
typedef struct { const char *set, *stones[3]; float wide, tall, higher, steep, soon, course[2]; } Kind;
extern const Kind Kinds[KINDS];
int KindOf(const char *set);

/* The black top of a cell as the game has put it together, or none: a cell that is built of things alone (a chasm, a temple) has no pieces of a set; then - on which of its sides the room ends, and how
 * high a wall is. Flat: how high its middle lies. Own - the game has put none together, but the pieces of its walls have theirs (a level under the open sky, a crypt in it) */
typedef struct { void *thing; int room, kind, number, ends, own; float place[3], low, flat; } Cell;
/* of a room: how high the highest of its cells lies, what most of its walls are; plain - however wide it is, its top does not rise */
typedef struct { float flat; short votes[KINDS]; short kind, plain; } Room;
/* a piece of the walls: which of the set's, its name there (+WCA00. ...), how it is turned, the cell */
typedef struct { const void *model; char name[17]; int cell, kind; float way[9]; } Wall;

/* whoever reckons gives these: the corners of the triangles of a cell's black top; of a model - of a piece of the walls with what hangs on it, of the black that hangs on it, of a thing alone. How many (0 - there
 * is none, or no room) */
enum { VAULT_STONES, VAULT_BLACK, VAULT_ALONE };
int VaultBlack(const Cell *cell, Point *to, int most);
int VaultModel(const void *model, int what, Point *to, int most);

/* a level: at first its cells and walls (they must stay till VaultEnd), then what bears its tops, then the top of each cell */
#define VAULT_CORNERS 16000
extern Point VaultPoints[VAULT_CORNERS];
extern float VaultUv[VAULT_CORNERS][2];
extern int VaultSmooth[VAULT_CORNERS / 3];      /* of a triangle: with which others it is one round face */
int VaultBegin(const Cell *cells, int count, const Room *rooms, const DWORD *room_of, int across, int down, const Wall *walls, int wall_count);
/* a thing that stands in the level: its name, the middle and half the size of the box round it in its own axes, those axes (three rows, the place) */
void VaultBears(const char *name, const void *model, const float *middle, const float *half, const float *way);
void VaultHill(const Point *corners, int count); /* what lies over the tops of a level under the open sky, corner by corner */
/* a level under the ground of which some rooms lie under the open sky (of each room, 1 - it does; it must stay till VaultEnd): they get no tops, and the others are looked at from there from outside */
void VaultSky(const BYTE *open);
void VaultRise(void);
int VaultShape(const Cell *cell, int bands);    /* corners of its triangles, three to each; the side that is seen has a x b towards the eye. bands - with the band of stone over the walls */
int VaultOuter(const Cell *cell, int corners);  /* the shape that has just been made becomes its own other side, for who looks at it from there; how many corners it has */
int VaultPillars(void);
const char *VaultTold(void);                    /* a word about it for the log */
void VaultSay(const Wall *wall);
void VaultEnd(void);
