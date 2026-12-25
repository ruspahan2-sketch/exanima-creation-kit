/* what the two parts of the water share (eck_water.c, eck_water_draw.c) */
#pragma once
#include "eck_game.h"

#define WATER_SIDE 30           /* samples along a cell of the level, 20 cm apart (WaterMap.cs) */

/* a cell of the level: how high its water stands, and what lies under it — {i16 depth, tenths of a cm; i16 how far the shore is, cm; u8 how strong the waves are; u8 how far a thing in the water is, cm},
   WATER_SIDE x WATER_SIDE of them, or one for all (flat); samples NULL — no water */
typedef struct { const BYTE *samples; float level, wet; int sea, flat; } WaterCell;      /* (wet — the share of it that is under water) */
/* where still water goes down to another that stands lower: a brook is heard there */
typedef struct { float x, z, drop; } WaterFall;
typedef struct { DWORD locale; int columns, rows; float x, z; WaterCell *cells; WaterFall *falls; int fall_count, open; } WaterLevel;     /* (open — a sea all along its rim goes on past it: GroundWater.FarSea) */

/* something has moved in the water since the last frame: from — to (X, Z), how wide it is, how much water it pushed there and pushes here, cm; foam 0 … 1 */
typedef struct { float from[2], to[2], wide, was, now, foam; } WaterStir;
#define MOST_STIRS 32

/* four numbers of a sample of a level, as the shader has them; a place without water is land */
void WaterSample(const WaterLevel *level, int c, int r, float out[4]);

/* the words the water is painted by; those its small waves are drawn by, and the waves: WATER_WAVES of a sea, of a pool, long ones of a sea, four numbers each (WaterWaves.cs) */
#define WATER_WAVES 36
typedef struct { char *look, *waves; const float *table; } WaterLook;

/* once a frame, in the thread that draws; anew — the first time for this level; high — how high the water lies about where he is; light — how strong the sun is, 0 … 1. 0 — nothing will be drawn any more */
int WaterDraw(const WaterLook *look, const WaterLevel *level, int anew, float high, float light, const WaterStir *stirs, int count, DWORD now, DWORD passed);
void WaterDrawAnew(void);
