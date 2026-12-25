/*
 * Places for the saves (the user's point 61): two items more in the menu of the game, SAVE and LOAD — LOAD also in the menu of who has died and in the first
 * menu — and a window of the game's own kind with ten places: a picture of where it was, the level, the character, when, how long it has been played.
 *
 * What the game does: it keeps one save for each story (Userdata\Exanima001.rsg) and writes over it whenever its menu opens, the level changes or the game ends;
 * a copy of it (.rcp, the checkpoint) is what is left when the character has died. A place is a copy of the first, in Userdata\eck_slots\<whose>\slot01.rsg, with
 * a picture (.bmp), a few words (.txt) and what the copy of the game was built of (.json, written by the kit: whose ground it is). To load it is to put it back
 * under the number of its story and to go through the black screen by what CONTINUE does (eck_saves.c). What was being played goes to a place of its own first
 * («before»): nothing is lost by a click.
 *
 * The keys F5 and F9 of the kit's test copy have their own save, the checkpoint: a place does not touch it, the window shows it as one more.
 *
 * The items are the game's own: records of its menu (FUN_100122c40, FUN_100124bb0) with other words, put in when the menu has measured them (FUN_100128450). The
 * window is a form of the game's (TGUIForm) with its buttons; the module only paints over them. The question before something is written over is its message box
 * (FUN_1000306b0).
 *
 * Nothing here happens without eck_slots.txt next to the exe, and nothing on another build. The research: research/evidence/slots_report.md.
 */
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <math.h>
#include <stdarg.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include "eck_net.h"
#include "eck_form.h"
#include "eck_menu.h"
#include "eck_mods.h"
#include "eck_slots.h"

static const Site Places[] = {
    {"Queue", 0x1A890, 24, "53 57 56 48 8D 64 24 E0 48 89 CB 48 89 D6 4C 89 C7 48 83 BB 08 08 00 00"},
    {"MenuOf", 0x122C40, 24, "53 48 8D 64 24 E0 89 CB 48 83 3D 20 D5 3C 00 00 75 46 4C 8B 05 D7 7C 37"},
    {"EndMenuOf", 0x124BB0, 24, "53 48 8D 64 24 E0 89 CB 48 83 3D F0 B5 3C 00 00 74 0E 48 8B 05 E7 B5 3C"},
    {"Escape", 0x127320, 24, "55 48 89 E5 48 8D 64 24 D0 48 89 4D F8 90 48 8B 05 2B 36 37 00 8B 50 40"},
    {"Measured", 0x128450, 24, "53 57 56 48 8D 64 24 E0 48 89 CB 48 8B 05 CE 24 37 00 F2 0F 2A 40 2C F2"},
    {"MenuClick", 0x128580, 19, "53 56 48 8D 64 24 D8 48 89 CB 31 F6 83 BB 08 02 00 00 02"},
    {"EndClick", 0x1248A0, 24, "53 57 56 41 54 48 8D 64 24 D8 48 89 CB 31 F6 8B 05 8B 2C 19 00 83 F8 02"},
    {"MenuPaint", 0x128F30, 24, "55 48 89 E5 48 8D A4 24 50 FF FF FF 48 89 9D 70 FF FF FF 48 89 BD 78 FF"},
    {"MenuHit", 0x128D80, 24, "55 48 89 E5 48 8D 64 24 C0 48 89 5D C0 48 89 7D C8 48 89 75 D0 4C 89 65"},
    {"MenuKeys", 0x128A70, 24, "53 57 56 48 8D 64 24 D0 48 89 CB 89 D6 0F 28 C2 31 FF 89 F0 25 00 01 00"},
    {"Hidden", 0x128D30, 24, "48 8D 64 24 D8 8B 81 60 01 00 00 83 E8 01 85 C0 7C 22 BA FF FF FF FF 90"},
    {"Words", 0x80F0, 24, "53 56 48 8D 64 24 D8 48 89 CB 48 89 D6 48 3B 33 74 25 66 90 48 85 F6 74"},
    {"Form", 0x2A8A0, 24, "55 48 89 E5 48 8D 64 24 C0 48 89 4D E8 48 89 55 F0 4C 89 45 F8 48 83 7D"},
    {"Rows", 0x2B200, 24, "53 57 56 41 54 48 8D 64 24 D8 48 89 CB 48 89 D6 44 89 C7 45 88 CC 80 BB"},
    {"Show", 0x29470, 24, "53 57 56 48 8D 64 24 E0 48 89 CB 40 88 D6 48 83 BB A0 00 00 00 00 75 11"},
    {"Pad", 0x22C740, 24, "53 57 56 41 54 41 55 48 8D 64 24 E0 49 89 CD 89 D3 45 89 C4 80 3D 75 5F"},
    {"Focus", 0x29AA0, 24, "55 48 89 E5 48 8D 64 24 C0 48 89 4D F8 89 55 F0 90 48 83 7D F8 00 75 44"},
    {"Mouse", 0x2F7E0, 24, "55 48 89 E5 48 8D 64 24 90 48 89 4D F0 88 55 F8 C6 45 EC 00 80 7D F8 00"},
    {"Close", 0x2C410, 24, "55 48 89 E5 48 8D 64 24 B0 48 89 5D D0 48 89 75 D8 48 89 4D F0 48 89 55"},
    {"FormPaint", 0x2F060, 24, "53 57 56 48 8D 64 24 E0 48 89 CB B9 10 00 00 00 E8 3B 53 1E 00 8B BB 90"},
    {"Box", 0x306B0, 24, "55 48 89 E5 48 8D 64 24 90 48 89 5D B8 48 89 7D C0 48 89 75 C8 4C 89 65"},
    {"DarkTheme", 0x223A10, 24, "48 8D 64 24 D8 48 83 3D 13 E8 38 00 00 75 71 E8 9C FF FF FF 48 8B 05 B5"},
    {"Anew", 0x26140, 8, "83 0D 19 45 47 00 03 C3"},
    {"BagsRead", 0x1395D0, 24, "53 56 48 8D 64 24 D8 48 83 3D C1 01 36 00 00 0F 84 87 01 00 00 48 8B 05"},
    {"Writes", 0x17F7F0, 24, "55 48 89 E5 48 8D 64 24 A0 48 89 5D C8 48 89 7D D0 48 89 75 D8 4C 89 65"},
    {"AnySaves", 0x17EC70, 24, "53 56 48 8D 64 24 D8 48 89 CB 40 30 F6 83 7B 08 00 7D 11 48 8B 15 46 99"},
    {"Font", 0x27080, 24, "48 8D 64 24 D8 48 89 C8 48 89 05 E1 35 47 00 48 8B 40 30 48 3B 05 66 45"},
    {"Text", 0x27180, 24, "53 57 56 41 54 48 8D 64 24 98 66 0F 7F 74 24 20 66 44 0F 7F 44 24 30 66"},
    {"Mode", 0x2143B0, 24, "48 8D 64 24 D8 89 C8 3B 05 F3 DD 39 00 0F 84 09 01 00 00 90 89 05 E6 DD"},
    {"Picture", 0x214310, 24, "53 48 8D 64 24 E0 48 89 C8 48 3B 05 E0 72 28 00 0F 84 7A 00 00 00 66 90"},
    {"Quad", 0x216C70, 24, "55 48 89 E5 48 8D A4 24 70 FF FF FF 48 89 5D 90 48 89 7D 98 48 89 75 A0"},
    {"Begins", 0x1F9840, 24, "C7 05 66 54 39 00 00 00 00 00 48 8B 05 FF 54 3B 00 48 89 05 08 55 3B 00"},
    {"CornersAt", 0x1F9AF0, 24, "57 56 48 89 C8 8B 0D B5 51 39 00 48 8D 15 EE 10 38 00 48 8D 3C CA 48 89"},
    {"PictureAt", 0x1F9A20, 24, "8B 15 8A 52 39 00 48 8D 05 C3 11 38 00 F3 0F 11 04 D0 8B 05 78 52 39 00"},
    {"PointAt", 0x1F98E0, 24, "F3 0F 58 05 78 54 3B 00 F3 0F 59 05 80 54 3B 00 8B 05 BA 53 39 00 48 6B"},
    {"Colour", 0x1F9AD0, 24, "88 0D BA 52 3B 00 88 15 B5 52 3B 00 44 88 05 AF 52 3B 00 44 88 0D A9 52"},
    {"Done", 0x1F9B50, 24, "53 48 8D 64 24 E0 8B 1D 54 51 39 00 C1 EB 02 83 FB 01 0F 8C 1C 01 00 00"},
};

#define MENU_A 0x4F0170         /* the first menu and that of the game that goes on (TMainMenu) */
#define MENU_B 0x4F01B0         /* the menu of who has died (TEndSessionMenu) */
#define CLASS_A 0x312ED0
#define CLASS_B 0x313290
#define HERO 0x4F0890           /* the record of the player's character: +0xC his name */
#define PAUSES 0x499860
#define SAVES 0x4F0C20          /* the saves of the mode: +0x34 the number of the one that is played */
#define STORY 0x4F0C00          /* those of the story: +8 how many, below 0 — nobody has looked; +0x10 their numbers, +0x18 the names of their characters */
#define NOT_WRITTEN 0x4F0C70    /* the game writes no save now */

/* of a menu: how many items, the first of them (its width, 1 — it cannot be chosen, a mark, its words), where it begins on the screen (a part of its height), how far
   the items are from one another, which is pressed, what menu it is, whether the name of the game is over it, whether a window lies over it */
#define ITEMS 0x160
#define ITEM(i) (0x168 + (i) * 0x18)
#define ITEM_SIZE 0x18
#define ITEM_WORDS 0x10
#define MOST_ITEMS 6
#define HOVER 0x6C
#define CHOSEN 0x70
#define SCALE 0x158
#define APART 0x1FC
#define HIGH 0x200
#define PRESSED 0x204
#define KIND 0x208
#define TITLE 0x216
#define COVERED 0x218

typedef __int64 (*ClickFn)(BYTE *menu, BYTE *event, __int64 what);
typedef void (*MenuFn)(BYTE *menu);
typedef void (*KindFn)(int kind);
typedef int (*HitFn)(BYTE *menu, int x, int y, BYTE **who, DWORD *cursor);
typedef DWORD (*KeysFn)(BYTE *menu, DWORD what, float how);
typedef void (*EscapeFn)(void *zero);
typedef void (*WordsFn)(void *place, const char *words);
typedef BYTE *(*BoxFn)(const char *title, const char *text, DWORD how, void *closed);
typedef void (*ModeFn)(int mode);
typedef void (*PointerFn)(void *p);
typedef void (*PairFn)(float a, float b);
typedef void (*PlainFn)(void);
typedef void (*ColourFn)(BYTE r, BYTE g, BYTE b, BYTE a);

/* ------------------------------------------------------------------ the kit's wishes (eck_slots.txt) */

enum
{
    SAY_SAVE, SAY_LOAD, SAY_TITLE_SAVE, SAY_TITLE_LOAD, SAY_BACK, SAY_EMPTY, SAY_QUICK, SAY_CHECKPOINT, SAY_BEFORE, SAY_PLAYED, SAY_HOURS, SAY_MINUTES, SAY_SECONDS, SAY_OVER_TITLE, SAY_OVER,
    SAY_DROP_TITLE, SAY_DROP, SAY_DROP_BEFORE, SAY_SAVED, SAY_DROPPED, SAY_FAILED, SAY_TOGETHER, SAY_GROUND, SAYS
};
static const char *const SayNames[SAYS] = {"save", "load", "titlesave", "titleload", "back", "empty", "quick", "checkpoint", "before", "played", "hours", "minutes", "seconds", "overtitle", "over",
                                           "droptitle", "drop", "dropbefore", "saved", "dropped", "failed", "together", "ground"};
static char *g_say[SAYS], *g_say_en[SAYS];

#define MOST_LEVELS 64
static struct { char file[16]; char *name, *name_en; } g_levels[MOST_LEVELS];
static int g_level_count;

#define SLOTS 10
static wchar_t g_dir[MAX_PATH], g_folder[MAX_PATH];     /* of the copy; of the places of whoever plays it */
static GroundOf g_grounds[MOST_GROUNDS];                /* the levels of this copy whose ground is not the game's own */
static int g_ground_count;
static int g_on, g_quick, g_told;

/* (a copy whose game speaks English — the words of the kit are not in it, or the player has chosen so) */
static const char *Say_(int i)
{
    char *s = WordsRussian() ? g_say[i] : g_say_en[i];
    return s ? s : g_say[i] ? g_say[i] : "";
}

static const char *LevelName(const char *file)
{
    int i;
    for (i = 0; i < g_level_count; i++)
        if (!_stricmp(g_levels[i].file, file))
        {
            char *s = WordsRussian() ? g_levels[i].name : g_levels[i].name_en;
            return s ? s : g_levels[i].name ? g_levels[i].name : file;
        }
    return file;
}

/* In a player's copy «Сохранение и загрузка» is one of the kit's mods (0.9.79, the user's point 91): switched off in the menu «Моды», the items are gone from the menus. The saves stay where they are */
static int g_by_mod;
static int SlotsThere(void) { return !g_by_mod || ModsFeature("saves") == 1; }

static int Load(const wchar_t *dir)
{
    wchar_t path[MAX_PATH], folder[64] = L"game";
    char line[512];
    FILE *f;
    _snwprintf_s(path, MAX_PATH, _TRUNCATE, L"%s\\eck_slots.txt", dir);
    if (_wfopen_s(&f, path, L"rb") || !f)
        return 0;
    if (!fgets(line, sizeof line, f) || strncmp(line, "eck-slots 1", 11))
    {
        Log("slots off file=not-ours-or-newer");
        fclose(f);
        return 0;
    }
    while (fgets(line, sizeof line, f))
    {
        int n = (int)strcspn(line, "\r\n"), i, english;
        char word[64];
        line[n] = 0;
        if ((english = !strncmp(line, "en ", 3)) != 0)
            memmove(line, line + 3, n - 2);
        if (sscanf_s(line, "quick %d", &g_quick) == 1 || sscanf_s(line, "told %d", &g_told) == 1 || sscanf_s(line, "mod %d", &g_by_mod) == 1)
            continue;
        if (g_ground_count < MOST_GROUNDS && sscanf_s(line, "ground %15s %lX", g_grounds[g_ground_count].level, (unsigned)sizeof g_grounds[0].level, &g_grounds[g_ground_count].hash) == 2)
        {
            g_ground_count++;
            continue;
        }
        if (sscanf_s(line, "folder %63s", word, (unsigned)sizeof word) == 1)
        {
            /* (letters, digits and dashes only: it is a name, not a way) */
            for (i = 0; word[i] && (isalnum((BYTE)word[i]) || word[i] == '-') && (BYTE)word[i] < 128; i++)
                folder[i] = (wchar_t)word[i];
            folder[i] = 0;
            if (!i || word[i])
                wcscpy_s(folder, 64, L"game");
        }
        else if (!strncmp(line, "say ", 4))
        {
            for (i = 0; i < SAYS; i++)
            {
                int k = (int)strlen(SayNames[i]);
                if (!strncmp(line + 4, SayNames[i], k) && line[4 + k] == ' ')
                    (english ? g_say_en : g_say)[i] = GameString(line + 5 + k, (int)strlen(line + 5 + k));
            }
        }
        else if (sscanf_s(line, "level %15s", word, (unsigned)sizeof word) == 1 && line[6 + strlen(word)] == ' ')
        {
            const char *name = line + 7 + strlen(word);
            for (i = 0; i < g_level_count && _stricmp(g_levels[i].file, word); i++)
                ;
            if (i == MOST_LEVELS)
                continue;
            if (i == g_level_count)
                strcpy_s(g_levels[g_level_count++].file, sizeof g_levels[0].file, word);
            if (english)
                g_levels[i].name_en = GameString(name, (int)strlen(name));
            else
                g_levels[i].name = GameString(name, (int)strlen(name));
        }
    }
    fclose(f);
    wcscpy_s(g_dir, MAX_PATH, dir);
    _snwprintf_s(g_folder, MAX_PATH, _TRUNCATE, L"%s\\Userdata\\eck_slots\\%s", dir, folder);
    return g_say[SAY_SAVE] && g_say[SAY_LOAD];
}

/* ------------------------------------------------------------------ pictures: the thread that draws */

#define GL_PACK_ROW_LENGTH_ 0x0D02
#define GL_PACK_ALIGNMENT_ 0x0D05
#define GL_UNPACK_ROW_LENGTH_ 0x0CF2
#define GL_UNPACK_ALIGNMENT_ 0x0CF5
#define GL_PIXEL_PACK_BUFFER_BINDING_ 0x88ED
#define GL_PIXEL_UNPACK_BUFFER_BINDING_ 0x88EF
#define GL_READ_FRAMEBUFFER_BINDING_ 0x8CAA
#define GL_READ_FRAMEBUFFER_ 0x8CA8
#define GL_TEXTURE_2D_ 0x0DE1
#define GL_BGR_ 0x80E0
#define GL_BYTES_ 0x1401

typedef void(WINAPI *GetIntegersFn)(unsigned what, int *to);
typedef void(WINAPI *PixelStoreFn)(unsigned what, int value);
typedef void(WINAPI *ReadPixelsFn)(int x, int y, int w, int h, unsigned format, unsigned type, void *to);
typedef void(WINAPI *GenTexturesFn)(int n, unsigned *names);
typedef void(WINAPI *TexImageFn)(unsigned target, int level, int inner, int w, int h, int border, unsigned format, unsigned type, const void *from);
typedef void(WINAPI *TexSubImageFn)(unsigned target, int level, int x, int y, int w, int h, unsigned format, unsigned type, const void *from);
typedef void(WINAPI *TexParameterFn)(unsigned target, unsigned what, int value);
typedef unsigned(WINAPI *GetErrorFn)(void);
typedef void(WINAPI *BindBufferFn)(unsigned target, unsigned name);
typedef PROC(WINAPI *ProcFn)(const char *name);

static struct
{
    GetIntegersFn integers;
    PixelStoreFn store;
    ReadPixelsFn read;
    GenTexturesFn names;
    TexImageFn image;
    TexSubImageFn part;
    TexParameterFn parameter;
    GetErrorFn error;
    BindBufferFn frame;     /* glBindFramebuffer; NULL — nobody needs it */
    int tried, there;
} g_gl;

static int Gl(void)
{
    HMODULE m = GetModuleHandleW(L"opengl32.dll");
    ProcFn proc;
    if (g_gl.tried)
        return g_gl.there;
    g_gl.tried = 1;
    if (!m)
        return 0;
    g_gl.integers = (GetIntegersFn)GetProcAddress(m, "glGetIntegerv");
    g_gl.store = (PixelStoreFn)GetProcAddress(m, "glPixelStorei");
    g_gl.read = (ReadPixelsFn)GetProcAddress(m, "glReadPixels");
    g_gl.names = (GenTexturesFn)GetProcAddress(m, "glGenTextures");
    g_gl.image = (TexImageFn)GetProcAddress(m, "glTexImage2D");
    g_gl.part = (TexSubImageFn)GetProcAddress(m, "glTexSubImage2D");
    g_gl.parameter = (TexParameterFn)GetProcAddress(m, "glTexParameteri");
    g_gl.error = (GetErrorFn)GetProcAddress(m, "glGetError");
    proc = (ProcFn)GetProcAddress(m, "wglGetProcAddress");
    g_gl.frame = proc ? (BindBufferFn)proc("glBindFramebuffer") : NULL;
    return g_gl.there = g_gl.integers && g_gl.store && g_gl.read && g_gl.names && g_gl.image && g_gl.part && g_gl.parameter && g_gl.error;
}

/* what is on the screen now, small: the middle of it, as wide as sixteen to nine */
static int Take(BYTE *picture)
{
    BYTE *screen = PTRAT(GAME(SCREEN), 0), *all;
    int w = screen ? I32AT(screen, 0x28) : 0, h = screen ? I32AT(screen, 0x2C) : 0, x, y, k, wide, high, left, low, frame = 0, buffer = 0, align = 4, row = 0;
    static BYTE lighter[256];
    if (!Gl() || w < PICTURE_W || h < PICTURE_H || w > 16384 || h > 16384)
        return 0;
    g_gl.integers(GL_PIXEL_PACK_BUFFER_BINDING_, &buffer);
    if (buffer)
        return 0;
    if (!lighter[255])
        /* (the game is dark, and so small a picture of it would be a black one) */
        for (x = 0; x < 256; x++)
            lighter[x] = (BYTE)(powf(x / 255.0f, 0.72f) * 255 + 0.5f);
    all = (BYTE *)HeapAlloc(GetProcessHeap(), 0, (SIZE_T)w * h * 3);
    if (!all)
        return 0;
    while (g_gl.error())
        ;
    g_gl.integers(GL_READ_FRAMEBUFFER_BINDING_, &frame);
    g_gl.integers(GL_PACK_ALIGNMENT_, &align);
    g_gl.integers(GL_PACK_ROW_LENGTH_, &row);
    if (frame && g_gl.frame)
        g_gl.frame(GL_READ_FRAMEBUFFER_, 0);
    g_gl.store(GL_PACK_ALIGNMENT_, 1);
    g_gl.store(GL_PACK_ROW_LENGTH_, 0);
    g_gl.read(0, 0, w, h, GL_BGR_, GL_BYTES_, all);
    g_gl.store(GL_PACK_ALIGNMENT_, align);
    g_gl.store(GL_PACK_ROW_LENGTH_, row);
    if (frame && g_gl.frame)
        g_gl.frame(GL_READ_FRAMEBUFFER_, (unsigned)frame);
    k = (int)g_gl.error();
    if (!k)
    {
        wide = min(w, h * PICTURE_W / PICTURE_H);
        high = min(h, w * PICTURE_H / PICTURE_W);
        left = (w - wide) / 2;
        low = (h - high) / 2;
        for (y = 0; y < PICTURE_H; y++)
            for (x = 0; x < PICTURE_W; x++)
            {
                int x0 = left + wide * x / PICTURE_W, x1 = left + wide * (x + 1) / PICTURE_W, y0 = low + high * y / PICTURE_H, y1 = low + high * (y + 1) / PICTURE_H, i, j, sum[3] = {0, 0, 0}, n = 0;
                for (j = y0; j < max(y1, y0 + 1); j++)
                    for (i = x0; i < max(x1, x0 + 1); i++, n++)
                    {
                        const BYTE *p = all + ((SIZE_T)j * w + i) * 3;
                        sum[0] += p[0], sum[1] += p[1], sum[2] += p[2];
                    }
                for (i = 0; i < 3; i++)
                    picture[(y * PICTURE_W + x) * 3 + i] = lighter[sum[i] / n];
            }
    }
    HeapFree(GetProcessHeap(), 0, all);
    if (k)
        Log("slots picture error=%X", k);
    return !k;
}

/* The pictures of all places in one of OpenGL's, four across; the game's drawing takes it as one of its own by a record like theirs (FUN_10006fc30): +0x18 0x200 — nothing more is to be set, +0x30 its
   kind (0xC000 — it has colours, else it is a mask), +0x40 the target, +0x58 the name */
#define ACROSS 4
#define DOWN 3
static BYTE g_sheet[0x100];
static BYTE g_pixels[ACROSS * DOWN * PICTURE_BYTES];
static int g_sheet_there;

static int Sheet(void)
{
    unsigned name = 0;
    int buffer = 0, align = 4, row = 0, x, y, k;
    static BYTE all[ACROSS * PICTURE_W * DOWN * PICTURE_H * 3];
    if (!Gl())
        return 0;
    g_gl.integers(GL_PIXEL_UNPACK_BUFFER_BINDING_, &buffer);
    if (buffer)
        return 0;
    if (!U32AT(g_sheet, 0x58))
    {
        g_gl.names(1, &name);
        if (!name)
            return 0;
        U32AT(g_sheet, 0x18) = 0x200;
        U32AT(g_sheet, 0x30) = 0xC000;
        *(WORD *)(g_sheet + 0x28) = ACROSS * PICTURE_W;
        *(WORD *)(g_sheet + 0x2A) = DOWN * PICTURE_H;
        U32AT(g_sheet, 0x40) = GL_TEXTURE_2D_;
        U32AT(g_sheet, 0x58) = name;
    }
    for (k = 0; k < ACROSS * DOWN; k++)
        for (y = 0; y < PICTURE_H; y++)
        {
            x = (k / ACROSS * PICTURE_H + y) * ACROSS * PICTURE_W + k % ACROSS * PICTURE_W;
            memcpy(all + x * 3, g_pixels + k * PICTURE_BYTES + y * PICTURE_W * 3, PICTURE_W * 3);
        }
    while (g_gl.error())
        ;
    /* (the game binds it, so that it knows what is bound) */
    ((PointerFn)GAME(0x214310))(NULL);
    ((PointerFn)GAME(0x214310))(g_sheet);
    g_gl.integers(GL_UNPACK_ALIGNMENT_, &align);
    g_gl.integers(GL_UNPACK_ROW_LENGTH_, &row);
    g_gl.store(GL_UNPACK_ALIGNMENT_, 1);
    g_gl.store(GL_UNPACK_ROW_LENGTH_, 0);
    g_gl.parameter(GL_TEXTURE_2D_, 0x2801, 0x2601);     /* linear, no smaller ones, the edge goes on */
    g_gl.parameter(GL_TEXTURE_2D_, 0x2800, 0x2601);
    g_gl.parameter(GL_TEXTURE_2D_, 0x2802, 0x812F);
    g_gl.parameter(GL_TEXTURE_2D_, 0x2803, 0x812F);
    g_gl.parameter(GL_TEXTURE_2D_, 0x813D, 0);
    g_gl.image(GL_TEXTURE_2D_, 0, 0x8058, ACROSS * PICTURE_W, DOWN * PICTURE_H, 0, GL_BGR_, GL_BYTES_, all);
    g_gl.store(GL_UNPACK_ALIGNMENT_, align);
    g_gl.store(GL_UNPACK_ROW_LENGTH_, row);
    k = (int)g_gl.error();
    if (k)
        Log("slots sheet error=%X", k);
    return !k;
}

/* ------------------------------------------------------------------ the places */

enum { TO_SAVE, TO_LOAD };
enum { ASK_NOTHING, ASK_OVER, ASK_DROP };
/* the cells of the window: the ten places, then the save of the key (the game's checkpoint), then what was being played when something was loaded last */
#define QUICK SLOTS
#define BEFORE (SLOTS + 1)
#define CELLS (SLOTS + 2)

static SlotInfo g_infos[CELLS];
static int g_pictured[CELLS], g_other[CELLS];   /* there is a picture; a level he has been in had another ground then */
static BYTE g_scene_picture[PICTURE_BYTES];     /* the scene as it was when the menu of the game opened */
static int g_scene_there;
static ULONGLONG g_menu_painted;

static int Number(void)
{
    BYTE *saves = PTRAT(GAME(SAVES), 0);
    return saves ? I32AT(saves, 0x34) : 0;
}

static void SavePath(wchar_t *to, int number, const wchar_t *kind)
{
    _snwprintf_s(to, MAX_PATH, _TRUNCATE, L"%s\\Userdata\\Exanima%03d%s", g_dir, number, kind);
}

static void NameOfCell(int cell, wchar_t name[16])
{
    if (cell == QUICK || cell == BEFORE)
        wcscpy_s(name, 16, cell == QUICK ? L"quick" : L"before");
    else
        _snwprintf_s(name, 16, _TRUNCATE, L"slot%02d", cell + 1);
}

/* what the kit says this copy was built of; NULL — nothing (a player's copy with mods) */
static const wchar_t *BuiltOf(void)
{
    static wchar_t path[MAX_PATH];
    _snwprintf_s(path, MAX_PATH, _TRUNCATE, L"%s\\Userdata\\eck_saves.json", g_dir);
    return FileThere(path) ? path : NULL;
}

static void HeroName(char name[17])
{
    BYTE *record = PTRAT(GAME(HERO), 0);
    int i;
    memset(name, 0, 17);
    for (i = 0; record && i < 16 && record[0xC + i] >= 32; i++)
        name[i] = (char)record[0xC + i];
}

static ULONGLONG Written(const wchar_t *path)
{
    WIN32_FILE_ATTRIBUTE_DATA a;
    return GetFileAttributesExW(path, GetFileExInfoStandard, &a) ? (ULONGLONG)a.ftLastWriteTime.dwHighDateTime << 32 | a.ftLastWriteTime.dwLowDateTime : 0;
}

/* the checkpoint of the story that is played: the key makes it, the game does at a gate and where a level says so. Its picture is of the key's, when that was the last */
static void LookQuick(int playing)
{
    SlotInfo *s = &g_infos[QUICK];
    wchar_t path[MAX_PATH], picture[MAX_PATH];
    ULONGLONG saved;
    FILETIME t, local;
    memset(s, 0, sizeof *s);
    g_pictured[QUICK] = 0;
    s->number = Number();
    if (!playing || s->number < 1)
        return;
    SavePath(path, s->number, L".rcp");
    if (!SaveRead(path, s))
        return;
    s->full = 1;
    HeroName(s->name);
    saved = Written(path);
    t.dwLowDateTime = (DWORD)saved;
    t.dwHighDateTime = (DWORD)(saved >> 32);
    if (FileTimeToLocalFileTime(&t, &local))
        FileTimeToSystemTime(&local, &s->when);
    _snwprintf_s(picture, MAX_PATH, _TRUNCATE, L"%s\\quick.bmp", g_folder);
    if (Written(picture) + 20000000 >= saved && Written(picture) < saved + 100000000)
        g_pictured[QUICK] = PictureRead(picture, g_pixels + QUICK * PICTURE_BYTES);
}

static DWORD GroundIn(const GroundOf *list, int count, const char *level)
{
    int i;
    for (i = 0; i < count; i++)
        if (!_stricmp(list[i].level, level))
            return list[i].hash;
    return 0;
}

static int OtherGround(const SlotInfo *s)
{
    int i;
    for (i = 0; s->told && i < s->been; i++)
        if (GroundIn(s->ground, s->grounds, s->levels[i]) != GroundIn(g_grounds, g_ground_count, s->levels[i]))
            return 1;
    return 0;
}

static void LookAt(int cell)
{
    wchar_t name[16], path[MAX_PATH];
    NameOfCell(cell, name);
    g_pictured[cell] = g_other[cell] = 0;
    if (!SlotRead(g_folder, name, &g_infos[cell]))
        return;
    g_other[cell] = OtherGround(&g_infos[cell]);
    _snwprintf_s(path, MAX_PATH, _TRUNCATE, L"%s\\%s.bmp", g_folder, name);
    g_pictured[cell] = PictureRead(path, g_pixels + cell * PICTURE_BYTES);
}

/* 1 — there is something to load */
static int LookAtAll(int playing)
{
    int i, any = 0;
    for (i = 0; i < CELLS; i++)
    {
        if (i == QUICK)
            LookQuick(playing);
        else
            LookAt(i);
        any |= g_infos[i].full;
    }
    g_sheet_there = Sheet();
    return any;
}

/* the same without the pictures: for the item of the menu */
static int Anything(void)
{
    int i;
    for (i = 0; i < CELLS; i++)
    {
        wchar_t name[16], path[MAX_PATH];
        SlotInfo look;
        NameOfCell(i, name);
        _snwprintf_s(path, MAX_PATH, _TRUNCATE, L"%s\\%s.rsg", g_folder, name);
        if (i != QUICK && SaveRead(path, &look))
            return 1;
    }
    return 0;
}

static int CheckpointThere(void)
{
    wchar_t path[MAX_PATH];
    SlotInfo look;
    SavePath(path, Number(), L".rcp");
    return Number() > 0 && SaveRead(path, &look);
}

/* ------------------------------------------------------------------ the window */

static struct
{
    BYTE *form, *box, *menu;        /* the window, the question over it, the menu under it */
    int what, cells, order[CELLS];  /* TO_…; how many cells it shows and which */
    int asks, asked;                /* ASK_…, about which cell */
    char status[200];
    ULONGLONG said;
} g_window;

static BYTE g_form[0x200];          /* the class of the window: the game's, with the painting ours */

#define TILE_W 300
#define TILE_H 84
#define GAP 8
#define LEFT 12
#define TOP 12

static void SayTime(Line *l, const SYSTEMTIME *t)
{
    if (WordsRussian())
        LineSay(l, "%02d.%02d.%04d   %02d:%02d", t->wDay, t->wMonth, t->wYear, t->wHour, t->wMinute);
    else
        LineSay(l, "%04d-%02d-%02d   %02d:%02d", t->wYear, t->wMonth, t->wDay, t->wHour, t->wMinute);
}

static void SayPlayed(Line *l, int seconds)
{
    if (seconds >= 3600)
        LineSay(l, "%s %d %s %d %s", Say_(SAY_PLAYED), seconds / 3600, Say_(SAY_HOURS), seconds / 60 % 60, Say_(SAY_MINUTES));
    else if (seconds >= 60)
        LineSay(l, "%s %d %s", Say_(SAY_PLAYED), seconds / 60, Say_(SAY_MINUTES));
    else
        LineSay(l, "%s %d %s", Say_(SAY_PLAYED), max(0, seconds), Say_(SAY_SECONDS));
}

static void PaintPicture(int cell, float x, float y, float w, float h, BYTE clear)
{
    PairFn picture = (PairFn)GAME(0x1F9A20), point = (PairFn)GAME(0x1F98E0);
    float u0 = (float)(cell % ACROSS) / ACROSS, u1 = u0 + 1.0f / ACROSS, v0 = (float)(cell / ACROSS) / DOWN, v1 = v0 + 1.0f / DOWN;
    ((ModeFn)GAME(0x2143B0))(2);
    ((PointerFn)GAME(0x214310))(g_sheet);
    ((PlainFn)GAME(0x1F9840))();
    ((ColourFn)GAME(0x1F9AD0))(255, 255, 255, clear);
    picture(u0, v0); point(x, y + h);
    picture(u0, v1); point(x, y);
    picture(u1, v1); point(x + w, y);
    picture(u1, v0); point(x + w, y + h);
    ((PlainFn)GAME(0x1F9B50))();
}

/* one place: its picture, what it is; the game has drawn its frame */
static void PaintCell(BYTE *tile, BYTE *drop, int cell, float alpha)
{
    BYTE *theme = PTRAT(GAME(THEME), 0), *font = PTRAT(GAME(FONT), 0);
    const SlotInfo *s = &g_infos[cell];
    int unit = I32AT(GAME(UNIT), 0), hover = (U32AT(tile, 0x1C) & 0xF0000) == 0x10000 || (U32AT(drop, 0x1C) & 0xF0000) == 0x10000;
    float x = I16AT(tile, 4), y = I16AT(tile, 6), w = I16AT(tile, 8), h = I16AT(tile, 0xA), edge = unit * 1.5f, ph = h - 2 * edge, pw = floorf(ph * PICTURE_W / PICTURE_H), left, step;
    Rgba usual, bright, dim;
    Line l;
    if (!theme || !font)
        return;
    memcpy(&usual, theme + 0xE4, 4);
    memcpy(&bright, theme + 0xE8, 4);
    memcpy(&dim, theme + 0xD4, 4);
    if (g_window.box)
    {
        /* (the question lies over the places, and one can look through it) */
        usual.a /= 4, bright.a /= 4, dim.a /= 4;
        alpha *= 0.4f;
        hover = 0;
    }
    ((ModeFn)GAME(0x2143B0))(1);
    {
        /* (the windows of the game let the scene through: by daylight the words would be lost in it) */
        Rgba shade = {0, 0, 0, 110}, dark = {0, 0, 0, 130}, glow = {255, 204, 140, 20};
        FormBox(x + 2, y + 2, x + w - 2, y + h - 2, shade);
        if (hover && s->full)
            FormBox(x + 2, y + 2, x + w - 2, y + h - 2, glow);
        FormBox(x + edge, y + edge, x + edge + pw, y + edge + ph, dark);
    }
    if (g_sheet_there && g_pictured[cell])
        PaintPicture(cell, x + edge, y + edge, pw, ph, (BYTE)((hover ? 255 : 215) * alpha));
    ((ModeFn)GAME(0x2143B0))(2);
    ((PointerFn)GAME(0x27080))(font);
    left = x + edge + pw + unit * 2;
    step = min(ph / 4, unit * 4.5f);
    /* (a text stands on its lower line) */
    y += edge + step - unit * 0.5f;
    if (cell == QUICK)
        /* (the game makes a checkpoint by itself at a gate: that one is not of the key) */
        LineSay(&l, "%s", Say_(g_quick && (g_pictured[QUICK] || !s->full) ? SAY_QUICK : SAY_CHECKPOINT));
    else if (cell == BEFORE)
        LineSay(&l, "%s", Say_(SAY_BEFORE));
    else if (s->full)
        LineSay(&l, s->name[0] ? "%d.  %s" : "%d.", cell + 1, s->name);
    else
        LineSay(&l, "%d.", cell + 1);
    LineFit(font, &l, (int)(x + w - left - unit * (cell == QUICK || !s->full ? 1 : 6)));
    LineWrite(left, y, &l, s->full ? bright : dim);
    if (!s->full)
    {
        LineSay(&l, "%s", Say_(SAY_EMPTY));
        LineWrite(left, y + step, &l, dim);
        return;
    }
    LineSay(&l, "%s", LevelName(s->level));
    LineFit(font, &l, (int)(x + w - left - unit));
    LineWrite(left, y + step, &l, usual);
    SayTime(&l, &s->when);
    LineWrite(left, y + step * 2, &l, usual);
    if (g_other[cell])
        LineSay(&l, "%s", Say_(SAY_GROUND));
    else
        SayPlayed(&l, s->played);
    LineFit(font, &l, (int)(x + w - left - unit));
    LineWrite(left, y + step * 3, &l, usual);
}

/* the cross of the game's windows, to give a place back */
static void PaintCross(BYTE *drop)
{
    BYTE *theme = PTRAT(GAME(THEME), 0);
    PairFn point = (PairFn)GAME(0x1F98E0);
    int unit = I32AT(GAME(UNIT), 0), hover = (U32AT(drop, 0x1C) & 0xF0000) == 0x10000;
    float side = (float)unit * 4, x = floorf(I16AT(drop, 4) + (I16AT(drop, 8) - side) / 2), y = floorf(I16AT(drop, 6) + (I16AT(drop, 0xA) - side) / 2);
    const BYTE *c = theme + 0x14A;
    ((ModeFn)GAME(0x2143B0))(2);
    ((PointerFn)GAME(0x214310))(PTRAT(theme, 0x168));
    if (hover)
        ((ColourFn)GAME(0x1F9AD0))(0xFF, 0xCC, 0x99, *GAME(0x2EAE60));
    else
        ((ColourFn)GAME(0x1F9AD0))(c[0], c[1], c[2], c[3]);
    ((PlainFn)GAME(0x1F9840))();
    ((PointerFn)GAME(0x1F9AF0))(GAME(0x2EB140));
    point(x + side, y);
    point(x, y);
    point(x, y + side);
    point(x + side, y + side);
    ((PlainFn)GAME(0x1F9B50))();
}

/* in the place of the form's own painting: first that, then what the places are */
static void OnWindow(BYTE *form)
{
    FormPaint(form);
    if (form != g_window.form)
        return;
    __try
    {
        BYTE *theme = PTRAT(GAME(THEME), 0), *font = PTRAT(GAME(FONT), 0), *back = FormRow(form, g_window.cells * 2);
        float alpha = F32AT(GAME(0x2EAE70), 0);
        int i;
        for (i = 0; i < g_window.cells; i++)
        {
            BYTE *drop = FormRow(form, i), *tile = FormRow(form, g_window.cells + i);
            if (!drop || !tile)
                break;
            PaintCell(tile, drop, g_window.order[i], alpha);
            if ((U32AT(drop, 0x1C) & 0x110) == 0)
                PaintCross(drop);
        }
        if (g_window.status[0] && back && theme && font && GetTickCount64() - g_window.said < 6000)
        {
            Line l;
            Rgba c;
            memcpy(&c, theme + 0xE8, 4);
            LineSay(&l, "%s", g_window.status);
            ((ModeFn)GAME(0x2143B0))(2);
            ((PointerFn)GAME(0x27080))(font);
            LineFit(font, &l, I16AT(back, 4) - I32AT(GAME(UNIT), 0) * 5);
            LineWrite((float)I32AT(GAME(UNIT), 0) * 4, I16AT(back, 6) + I16AT(back, 0xA) / 2.0f + I32AT(font, 0xC) / 2.0f - 1, &l, c);
        }
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("slots fault painting");
    }
}

static void Status(const char *format, ...)
{
    va_list args;
    va_start(args, format);
    _vsnprintf_s(g_window.status, sizeof g_window.status, _TRUNCATE, format, args);
    va_end(args);
    g_window.said = GetTickCount64();
}

/* which of the cells can be chosen, which given back */
static void Refresh(void)
{
    int i;
    for (i = 0; g_window.form && i < g_window.cells; i++)
    {
        BYTE *drop = FormRow(g_window.form, i), *tile = FormRow(g_window.form, g_window.cells + i);
        int cell = g_window.order[i], full = g_infos[cell].full;
        U32AT(tile, 0x1C) = (U32AT(tile, 0x1C) & ~0x10u) | (g_window.what == TO_LOAD && !full ? 0x10 : 0);
        U32AT(drop, 0x1C) = (U32AT(drop, 0x1C) & ~0x110u) | (!full || cell == QUICK ? 0x110 : 0);
    }
    ((PlainFn)GAME(0x26140))();
}

static BYTE g_table[CELLS * 2 + 1][ROW];

static void OnCell(BYTE *row);
static void OnDrop(BYTE *row);

static void OnBack(BYTE *row)
{
    FormClose(PTRAT(row, 0x20));
}

/* a window of ours over a menu has been closed: the menu is there again */
void MenuFree(BYTE *menu)
{
    __try
    {
        if (menu && (menu == PTRAT(GAME(MENU_A), 0) || menu == PTRAT(GAME(MENU_B), 0)))
        {
            menu[COVERED] = 0;
            if (menu[0x79] && U32AT(GAME(STATE), 0))
            {
                ((void (*)(BYTE *, DWORD, int))GAME(0x22C740))(menu, 0, 0);
                ((void (*)(BYTE *, int))GAME(0x29AA0))(menu, -1);
            }
        }
        ((char (*)(BYTE *, char))GAME(0x2F7E0))(PTRAT(GAME(MOUSE), 0), 1);
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("slots fault closing");
    }
}

/* the window has been closed: by its cross, by «back», by Esc, or because a save is being opened */
static void OnClosed(BYTE *form)
{
    BYTE *menu = g_window.menu;
    if (form != g_window.form)
        return;
    g_window.form = NULL;
    /* (the first menu has the item only while there is something to load) */
    if (!Anything())
        MenuFirst(menu);
    MenuFree(menu);
}

void MenuFirst(BYTE *menu)
{
    if (menu && menu == PTRAT(GAME(MENU_A), 0) && I32AT(menu, KIND) == 0)
        ((KindFn)GAME(0x122C40))(0);
}

static int Playing(void)
{
    DWORD state = U32AT(GAME(STATE), 0);
    return PTRAT(GAME(PLAYER), 0) != NULL && U32AT(GAME(MODE), 0) == 4 && (state == 3 || state == 5);
}

static void Show(BYTE *menu, int what)
{
    BYTE *screen = PTRAT(GAME(SCREEN), 0), *form;
    int i, n = 0, spot[CELLS], last = 0, rows, tile, room, high;
    if (g_window.form || !screen)
        return;
    memset(&g_window, 0, sizeof g_window);
    LookAtAll(Playing());
    /* (the key's save and what was before are no places of their own: they stand over them while there are any) */
    for (i = QUICK; i <= BEFORE && what == TO_LOAD; i++)
        if (g_infos[i].full)
        {
            spot[n] = last++;
            g_window.order[n++] = i;
        }
    last += last & 1;
    for (i = 0; i < SLOTS; i++)
    {
        spot[n] = last++;
        g_window.order[n++] = i;
    }
    rows = (last + 1) / 2;
    /* (all of it stands in a low window of the game too, and «You have died» is seen over it: 76 are for the frame and the button, 116 stay free above and below) */
    room = I32AT(screen, 0x2C) * 4 / max(3, I32AT(GAME(UNIT), 0));
    tile = max(56, min(TILE_H, (room - 76 - 116) / rows - GAP) & ~3);
    high = TOP + rows * (tile + GAP) + 28;
    for (i = 0; i < n; i++)
    {
        int x = LEFT + (spot[i] & 1) * (TILE_W + GAP), y = TOP + spot[i] / 2 * (tile + GAP);
        FormPut(g_table, i, 5, x + TILE_W - 24, y + 4, 20, 20, NULL, 0, (void *)OnDrop);
        FormPut(g_table, n + i, 1, x, y, TILE_W, tile, NULL, FRAMED, (void *)OnCell);
    }
    FormPut(g_table, n * 2, 1, LEFT + 2 * TILE_W + GAP - 120, high - 24, 120, 24, Say_(SAY_BACK), FRAMED, (void *)OnBack);
    form = FormMake(g_form, Say_(what == TO_SAVE ? SAY_TITLE_SAVE : SAY_TITLE_LOAD), LEFT * 2 + TILE_W * 2 + GAP + 12, high + 36, g_table, n * 2 + 1, OnClosed);
    if (!form)
        return;
    g_window.form = form;
    g_window.menu = menu;
    g_window.what = what;
    g_window.cells = n;
    Refresh();
    /* (a controller begins at the first place that can be chosen) */
    for (i = 0; i < n && (U32AT(FormRow(form, n + i), 0x1C) & 0x10); i++)
        ;
    FormShow(form, i < n ? n + i : 2 * n);
    menu[COVERED] = 1;
    if (g_told)
        Log("slots window %s cells=%d at %d %d size %d %d unit %d", what == TO_SAVE ? "save" : "load", n, I32AT(form, 0x20), I32AT(form, 0x24), I32AT(form, 0x28), I32AT(form, 0x2C), I32AT(GAME(UNIT), 0));
}

/* ------------------------------------------------------------------ saving, loading, giving a place back */

static void Folders(void)
{
    wchar_t path[MAX_PATH];
    _snwprintf_s(path, MAX_PATH, _TRUNCATE, L"%s\\Userdata\\eck_slots", g_dir);
    CreateDirectoryW(path, NULL);
    CreateDirectoryW(g_folder, NULL);
}

static void GroundsNow(SlotInfo *s)
{
    s->grounds = g_ground_count;
    memcpy(s->ground, g_grounds, sizeof g_grounds);
}

static int SaveInto(int cell)
{
    SlotInfo s;
    wchar_t path[MAX_PATH], name[16];
    DWORD began = GetTickCount();
    int ok;
    memset(&s, 0, sizeof s);
    if (!SavesWrite(PTRAT(GAME(PLAYER), 0)))
        return 0;
    s.number = SavesNumber();
    HeroName(s.name);
    GetLocalTime(&s.when);
    GroundsNow(&s);
    SavePath(path, s.number, L".rsg");
    NameOfCell(cell, name);
    Folders();
    ok = SlotWrite(g_folder, name, path, BuiltOf(), &s, g_scene_there ? g_scene_picture : NULL);
    Log("slots save cell=%d number=%d ok=%d ms=%lu", cell + 1, s.number, ok, GetTickCount() - began);
    return ok;
}

/* what is about to be opened; the story that is being played (0 — none), whose it is, whether he lives */
static struct { int cell, played, alive; char name[17]; } g_open;

static int SavesThere(int number)
{
    wchar_t path[MAX_PATH];
    SavePath(path, number, L".rsg");
    if (FileThere(path))
        return 1;
    SavePath(path, number, L".rcp");
    return FileThere(path);
}

/* the character of a story by the list of the game; NULL — it has no such story */
static const char *HeroOf(int number)
{
    BYTE *story = PTRAT(GAME(STORY), 0);
    int n = story ? I32AT(story, 8) : 0, i;
    for (i = 0; i < n; i++)
        if (I32AT(PTRAT(story, 0x10), i * 4) == number)
        {
            const char *name = PTRAT(story, 0x18) ? *(const char **)(PTRAT(story, 0x18) + (SIZE_T)i * 8) : NULL;
            return name ? name : "";
        }
    return NULL;
}

/* the save of a story is kept as what was played before: its own, else the checkpoint — he has died */
static void KeepBefore(int number, const char *name, const BYTE *picture)
{
    static const wchar_t *const kinds[] = {L".rsg", L".rcp"};
    wchar_t path[MAX_PATH];
    SlotInfo s;
    FILETIME t, local;
    ULONGLONG written;
    int i;
    for (i = 0; i < 2 && number > 0; i++)
    {
        memset(&s, 0, sizeof s);
        SavePath(path, number, kinds[i]);
        if (!SaveRead(path, &s))
            continue;
        s.number = number;
        strcpy_s(s.name, sizeof s.name, name ? name : "");
        GroundsNow(&s);
        written = Written(path);
        t.dwLowDateTime = (DWORD)written;
        t.dwHighDateTime = (DWORD)(written >> 32);
        GetLocalTime(&s.when);
        if (FileTimeToLocalFileTime(&t, &local))
            FileTimeToSystemTime(&local, &s.when);
        Log("slots kept before: number=%d %S ok=%d", s.number, kinds[i], SlotWrite(g_folder, L"before", path, BuiltOf(), &s, picture));
        return;
    }
}

/* By which number a place goes back: the one of its story, when that story is still there or nobody has the number; else the lowest free one — another character lives under it by now */
static int NumberFor(const SlotInfo *s)
{
    const char *there = HeroOf(s->number);
    int k;
    if (there ? !s->name[0] || !strcmp(there, s->name) : !SavesThere(s->number))
        return s->number;
    for (k = 1; k < 1000; k++)
        if (!HeroOf(k) && !SavesThere(k))
            return k;
    return s->number;
}

/* The screen is black, the game that was going on has ended and let go of its file (eck_saves.c, Opens): which story is to be opened. What would be lost is kept first: the save that is written over, or
   what was being played when nobody could come back to it. 0 — nothing has been put there: the story as it was */
static int Put(void)
{
    wchar_t from[MAX_PATH], fresh[MAX_PATH], to[MAX_PATH], name[16];
    BYTE *story = PTRAT(GAME(STORY), 0);
    const BYTE *picture = g_open.alive && g_scene_there ? g_scene_picture : NULL;
    SlotInfo s;
    int ok, number, known, i;
    Folders();
    if (g_open.cell == QUICK)
    {
        KeepBefore(g_open.played, g_open.name, picture);
        return g_open.played;
    }
    NameOfCell(g_open.cell, name);
    _snwprintf_s(from, MAX_PATH, _TRUNCATE, L"%s\\%s.rsg", g_folder, name);
    _snwprintf_s(fresh, MAX_PATH, _TRUNCATE, L"%s\\opening.tmp", g_folder);
    /* (the place itself may be the one that is written now) */
    if (!SlotRead(g_folder, name, &s) || !FileOver(from, fresh))
    {
        Log("slots cannot read the place, error %lu", GetLastError());
        return 0;
    }
    /* (the list of the saves is made anew when it has to be: nothing of the game that ended needs what that reads over) */
    if (story && I32AT(story, 8) < 0)
        ((char (*)(BYTE *))GAME(0x17EC70))(story);
    number = NumberFor(&s);
    known = HeroOf(number) != NULL;
    if (g_open.played && (number == g_open.played || !SavesThere(number)))
        KeepBefore(g_open.played, g_open.name, picture);
    else
        KeepBefore(number, HeroOf(number), NULL);
    SavePath(to, number, L".rsg");
    ok = FileOver(fresh, to);
    /* the checkpoint is where he comes back to when he dies. That of the key is the player's own: it stays */
    SavePath(to, number, L".rcp");
    if (ok && !(g_quick && FileThere(to)))
        FileOver(fresh, to);
    DeleteFileW(fresh);
    if (story && !known)
        I32AT(story, 8) = -1;
    /* (the other places of this story belong to it by its new number too: the next time none of them begins one more) */
    for (i = 0; ok && number != s.number && i < CELLS; i++)
        if (i != QUICK)
        {
            NameOfCell(i, name);
            SlotNumber(g_folder, name, s.name, s.number, number);
        }
    Log("slots put cell=%d number=%d of %d ok=%d", g_open.cell + 1, number, s.number, ok);
    return ok ? number : 0;
}

static int LoadFrom(int cell)
{
    SlotInfo *s = &g_infos[cell];
    wchar_t path[MAX_PATH], name[16];
    int playing = Playing();
    if (cell == QUICK)
        SavePath(path, SavesNumber(), L".rcp");
    else
    {
        NameOfCell(cell, name);
        _snwprintf_s(path, MAX_PATH, _TRUNCATE, L"%s\\%s.rsg", g_folder, name);
    }
    if (!s->full || !SaveRead(path, s))
        return 0;
    memset(&g_open, 0, sizeof g_open);
    g_open.cell = cell;
    g_open.played = playing ? SavesNumber() : 0;
    g_open.alive = playing && U32AT(GAME(STATE), 0) == 3;
    if (playing)
        HeroName(g_open.name);
    /* (the key's save is the checkpoint; a place is a save of the game) */
    if (!SavesOpen(cell == QUICK, Put))
        return 0;
    Log("slots load cell=%d number=%d level=%s played=%d", cell + 1, s->number, s->level, g_open.played);
    return 1;
}

/* what the menu says instead of opening the window; while it does its items are not drawn: they would show through */
static BYTE *g_note;

static void OnNoted(BYTE *box)
{
    if (box == g_note)
        g_note = NULL;
}

static void Tell(const char *title, const char *text)
{
    if (!g_note)
        g_note = ((BoxFn)GAME(0x306B0))(title, text, 0xC1, (void *)OnNoted);
}

static void Save(int cell)
{
    if (SaveInto(cell))
        Status(Say_(SAY_SAVED), cell + 1);
    else
        Status("%s", Say_(SAY_FAILED));
    LookAtAll(1);
    Refresh();
}

static void OnAnswer(BYTE *box)
{
    int yes = U32AT(box, 0x138) == 1, cell = g_window.asked;
    if (box != g_window.box)
        return;
    g_window.box = NULL;
    if (!yes || !g_window.form)
        return;
    if (g_window.asks == ASK_OVER)
        Save(cell);
    else if (g_window.asks == ASK_DROP)
    {
        wchar_t name[16];
        NameOfCell(cell, name);
        if (SlotDrop(g_folder, name))
            Status(cell == BEFORE ? "" : Say_(SAY_DROPPED), cell + 1);
        else
            Status("%s", Say_(SAY_FAILED));
        Log("slots drop cell=%d", cell + 1);
        LookAtAll(Playing());
        Refresh();
    }
}

static void Ask(int asks, int cell)
{
    static char *texts[8], *text;
    static int next;
    Line l;
    const char *title = Say_(asks == ASK_OVER ? SAY_OVER_TITLE : SAY_DROP_TITLE);
    if (g_window.box)
        return;
    if (cell == BEFORE)
        LineSay(&l, "%s", Say_(SAY_DROP_BEFORE));
    else
        LineSay(&l, Say_(asks == ASK_OVER ? SAY_OVER : SAY_DROP), cell + 1);
    /* (the box keeps the text it is given for as long as it is shown, and it goes away slowly) */
    if (texts[next])
        HeapFree(GetProcessHeap(), 0, texts[next] - 24);
    text = texts[next] = GameString(l.text, (int)strlen(l.text));
    next = (next + 1) % 8;
    g_window.asks = asks;
    g_window.asked = cell;
    g_window.box = ((BoxFn)GAME(0x306B0))(title, text, 0xC3, (void *)OnAnswer);
}

static int CellOf(const BYTE *row, int first)
{
    SIZE_T i = g_window.form ? (SIZE_T)(row - PTRAT(g_window.form, 0x98)) / ROW : 0;
    return g_window.form && i >= (SIZE_T)first && i < (SIZE_T)(first + g_window.cells) ? g_window.order[i - first] : -1;
}

static void OnCell(BYTE *row)
{
    int cell = CellOf(row, g_window.cells);
    if (cell < 0 || g_window.box)
        return;
    if (g_window.what == TO_SAVE)
    {
        if (g_infos[cell].full)
            Ask(ASK_OVER, cell);
        else
            Save(cell);
    }
    else if (LoadFrom(cell))
        FormClose(g_window.form);
    else
        Status("%s", Say_(SAY_FAILED));
}

/* (a word is chosen when the button of the mouse goes down, and the window under it comes to the front after that: the question a moment later) */
static char AskDrop(void *cell)
{
    if (g_window.form && !g_window.box)
        Ask(ASK_DROP, (int)(LONG_PTR)cell);
    return 0;
}

static void OnDrop(BYTE *row)
{
    int cell = CellOf(row, 0);
    if (cell >= 0 && cell != QUICK && g_infos[cell].full && !g_window.box)
        ((QueueFn)GAME(0x1A890))(GAME(MAIN_QUEUE), AskDrop, (void *)(LONG_PTR)cell);
}

/* ------------------------------------------------------------------ the menus */

static MenuFn g_measure;
static EscapeFn g_escape;
static volatile LONG g_wanted, g_menu_opens;    /* the key has saved; the menu of the game is about to be drawn for the first time */

/* What is added to the menus: SAVE and LOAD of this file, what other parts have (MenuAdd). A menu of the game has room for six items. Those after the sixth stand here: they are painted, found and
   chosen by the game's own functions, with the menu showing them alone for that moment */
#define MOST_ADDED 6
#define MOST_MORE 4
static MenuItem g_added[MOST_ADDED];
static int g_added_count;
static struct { int count; BYTE items[MOST_MORE][ITEM_SIZE]; } g_more;
typedef struct { BYTE items[MOST_MORE * ITEM_SIZE]; int count, hover, pressed; float high; BYTE title; } Kept;

static void Alone(BYTE *menu, Kept *was)
{
    memcpy(was->items, menu + ITEM(0), sizeof was->items);
    was->count = I32AT(menu, ITEMS);
    was->hover = I32AT(menu, HOVER);
    was->pressed = I32AT(menu, PRESSED);
    was->high = F32AT(menu, HIGH);
    was->title = menu[TITLE];
    memcpy(menu + ITEM(0), g_more.items, (SIZE_T)g_more.count * ITEM_SIZE);
    I32AT(menu, ITEMS) = g_more.count;
    I32AT(menu, HOVER) = max(0, was->hover - MOST_ITEMS);
    I32AT(menu, PRESSED) = max(0, was->pressed - MOST_ITEMS);
    F32AT(menu, HIGH) = (floorf(I32AT(PTRAT(GAME(SCREEN), 0), 0x2C) * was->high + 0.5f) + MOST_ITEMS * floorf(I32AT(menu, APART) * F32AT(menu, SCALE) + 0.5f)) / I32AT(PTRAT(GAME(SCREEN), 0), 0x2C);
    menu[TITLE] = 0;
}

static void Together(BYTE *menu, const Kept *was)
{
    memcpy(g_more.items, menu + ITEM(0), (SIZE_T)g_more.count * ITEM_SIZE);
    memcpy(menu + ITEM(0), was->items, sizeof was->items);
    I32AT(menu, ITEMS) = was->count;
    I32AT(menu, HOVER) = was->hover;
    I32AT(menu, PRESSED) = was->pressed;
    F32AT(menu, HIGH) = was->high;
    menu[TITLE] = was->title;
}

static int More(const BYTE *menu) { return menu == PTRAT(GAME(MENU_A), 0) ? g_more.count : 0; }
static int Items(const BYTE *menu) { return I32AT(menu, ITEMS) + More(menu); }
static BYTE *ItemAt(BYTE *menu, int i) { return i < 0 || i >= Items(menu) ? NULL : i < MOST_ITEMS ? menu + ITEM(i) : g_more.items[i - MOST_ITEMS]; }
#define WORDS_OF(item) (*(const char **)((item) + ITEM_WORDS))

void MenuAdd(const MenuItem *item)
{
    if (g_added_count < MOST_ADDED)
        g_added[g_added_count++] = *item;
}

/* 0 — save, 1 — load, from 2 on the added ones; -1 — an item of the game's */
static int Ours(const BYTE *item)
{
    const char *w = item ? WORDS_OF(item) : NULL;
    int i;
    if (!w)
        return -1;
    if (w == g_say[SAY_SAVE] || w == g_say_en[SAY_SAVE])
        return 0;
    if (w == g_say[SAY_LOAD] || w == g_say_en[SAY_LOAD])
        return 1;
    for (i = 0; i < g_added_count; i++)
        if (w == g_added[i].russian || w == g_added[i].english)
            return i + 2;
    return -1;
}

static const char *OurWords(int what)
{
    return what < 2 ? Say_(what ? SAY_LOAD : SAY_SAVE) : WordsRussian() ? g_added[what - 2].russian : g_added[what - 2].english;
}

static void Marks(BYTE *menu);

typedef struct { int count; BYTE items[MOST_ITEMS + MOST_MORE][ITEM_SIZE]; } Whole;

/* one more, after this one of the game's own (and after what already stands there) */
static void Insert(Whole *all, int after, int what)
{
    int at = 0, own = 0;
    while (at < all->count && own < after)
        own += Ours(all->items[at++]) < 0;
    while (at < all->count && Ours(all->items[at]) >= 0)
        at++;
    if (all->count >= MOST_ITEMS + MOST_MORE)
        return;
    memmove(all->items[at + 1], all->items[at], (SIZE_T)(all->count - at) * ITEM_SIZE);
    memset(all->items[at], 0, ITEM_SIZE);
    /* (nobody owns these words: the game counts no owners of them) */
    WORDS_OF(all->items[at]) = OurWords(what);
    all->count++;
}

/* the kit's quick start: the button of who has died goes back to the save or begins the level anew; else it is the way out */
static int QuickStart(void)
{
    static const BYTE first[] = {0x48, 0x83, 0xEC, 0x28, 0x48, 0x8B, 0x05, 0x65};
    return !memcmp(GAME(0x1243C0), first, sizeof first);
}

/* a menu has got its items, or is measured again: in another language, in another size of the window */
static void Arrange(BYTE *menu)
{
    int a = menu == PTRAT(GAME(MENU_A), 0), b = menu == PTRAT(GAME(MENU_B), 0), kind = I32AT(menu, KIND), story = U32AT(GAME(MODE), 0) == 4, there = SlotsThere(), i, ours = 0, was;
    Whole all;
    if (!a && !b)
        return;
    for (i = 0; i < I32AT(menu, ITEMS); i++)
        ours += Ours(menu + ITEM(i)) >= 0;
    if (ours)
    {
        for (i = 0; i < Items(menu); i++)
            if ((ours = Ours(ItemAt(menu, i))) >= 0)
                WORDS_OF(ItemAt(menu, i)) = OurWords(ours);
        return;
    }
    if (a)
        g_more.count = 0;
    /* (the game puts only the mark of the second item right, that of the third not always: the others never had one) */
    for (i = 0; i < MOST_ITEMS; i++)
        if (i != 1)
            U32AT(menu, ITEM(i) + 4) = 0;
    all.count = was = I32AT(menu, ITEMS);
    memcpy(all.items, menu + ITEM(0), (SIZE_T)was * ITEM_SIZE);
    if (!there)
        ;
    else if (a && kind == 2 && story)
    {
        Insert(&all, 1, 0);
        Insert(&all, 1, 1);
    }
    else if (a && kind == 0 && Anything())
        Insert(&all, 2, 1);
    else if (b && kind == 2 && story && Anything())
    {
        Insert(&all, QuickStart(), 1);
        F32AT(menu, HIGH) = 0.85f;
    }
    else if (b && kind == 4 && story && Anything())
    {
        Insert(&all, 1, 1);
        F32AT(menu, HIGH) = 0.78f;
    }
    for (i = 0; a && i < g_added_count; i++)
        if (g_added[i].kind == kind && (kind == 0 || story || g_added[i].anywhere) && (!g_added[i].there || g_added[i].there()))
            Insert(&all, g_added[i].after, i + 2);
    if (all.count == was || (b && all.count > MOST_ITEMS))
        return;
    if (a && kind == 2)
        F32AT(menu, HIGH) = 0.482f - 0.0306f * all.count;
    else if (a && kind == 0 && all.count > 8)
        /* (eight stand below the name of the game as six did, nine a little higher) */
        F32AT(menu, HIGH) = 0.35f;
    /* (words of an item the menu had before and has not now) */
    for (i = was; i < MOST_ITEMS; i++)
        ((WordsFn)GAME(0x80F0))(menu + ITEM(i) + ITEM_WORDS, NULL);
    memset(menu + ITEM(0), 0, MOST_ITEMS * ITEM_SIZE);
    I32AT(menu, ITEMS) = min(all.count, MOST_ITEMS);
    memcpy(menu + ITEM(0), all.items, (SIZE_T)I32AT(menu, ITEMS) * ITEM_SIZE);
    if (all.count > MOST_ITEMS)
    {
        g_more.count = all.count - MOST_ITEMS;
        memcpy(g_more.items, all.items[MOST_ITEMS], (SIZE_T)g_more.count * ITEM_SIZE);
    }
    Marks(menu);
}

/* in the place of FUN_100128450 */
static void OnMeasured(BYTE *menu)
{
    while (!g_measure)
        Sleep(0);
    __try
    {
        Arrange(menu);
        if (More(menu))
        {
            Kept was;
            Alone(menu, &was);
            g_measure(menu);
            Together(menu, &was);
        }
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("slots fault menu");
    }
    g_measure(menu);
}

/* in the place of FUN_100127320, which Esc calls: first our own windows close */
static void OnEscape(void *zero)
{
    while (!g_escape)
        Sleep(0);
    if (g_window.box)
        FormClose(g_window.box);
    else if (g_window.form)
        FormClose(g_window.form);
    else if (!MenuEscape())
    {
        g_escape(zero);
        InterlockedExchange(&g_menu_opens, 1);
    }
}

/* one of ours has been chosen; 1 — it was */
static int Chosen(BYTE *menu)
{
    int i = I32AT(menu, CHOSEN) - 1, what = Ours(ItemAt(menu, i)), k, before = 0;
    if (I32AT(menu, CHOSEN) < 1)
        return 0;
    if (what < 0)
    {
        /* one of the game's: by the number it knows it by */
        for (k = 0; k < i; k++)
            before += Ours(ItemAt(menu, k)) >= 0;
        I32AT(menu, CHOSEN) = i + 1 - before;
        return 0;
    }
    I32AT(menu, CHOSEN) = I32AT(menu, PRESSED) = 0;
    if (what >= 2)
        g_added[what - 2].chosen(menu);
    else if (NetOn())
        Tell(Say_(what ? SAY_TITLE_LOAD : SAY_TITLE_SAVE), Say_(SAY_TOGETHER));
    else
        Show(menu, what ? TO_LOAD : TO_SAVE);
    return 1;
}

static __int64 OnMenu(BYTE *menu, BYTE *event, __int64 what)
{
    return Chosen(menu) ? 0 : ((ClickFn)GAME(0x128580))(menu, event, what);
}

static __int64 OnEndMenu(BYTE *menu, BYTE *event, __int64 what)
{
    return Chosen(menu) ? 0 : ((ClickFn)GAME(0x1248A0))(menu, event, what);
}

void MenuCover(BYTE *menu) { menu[COVERED] = 1; }

void MenuAnew(void)
{
    BYTE *menu = PTRAT(GAME(MENU_A), 0);
    if (!g_on || !menu)
        return;
    ((MenuFn)GAME(0x128450))(menu);
    FormAnew();
}

int MenuAble(BYTE *menu, int item)
{
    int i, own = 0;
    for (i = 0; i < Items(menu); i++)
        if (Ours(ItemAt(menu, i)) < 0 && ++own == item)
            return !(U32AT(ItemAt(menu, i), 4) & 1);
    return 0;
}

void MenuChoose(BYTE *menu, int item)
{
    I32AT(menu, CHOSEN) = item;
    ((ClickFn)GAME(0x128580))(menu, PTRAT(GAME(MOUSE), 0), 0);
}

/* which of ours can be chosen now */
static void Marks(BYTE *menu)
{
    int i, dead = U32AT(GAME(STATE), 0) != 3, n = Items(menu);
    for (i = 0; i < n; i++)
    {
        BYTE *item = ItemAt(menu, i);
        int what = Ours(item);
        if (what == 0)
            U32AT(item, 4) = dead || *GAME(NOT_WRITTEN) ? 1 : 0;
        else if (what == 1)
            U32AT(item, 4) = Anything() || CheckpointThere() ? 0 : 1;
        else if (what >= 2)
            U32AT(item, 4) = !g_added[what - 2].able || g_added[what - 2].able() ? 0 : 1;
    }
}

/* The menu of the game has been opened: the picture for a place, of the scene before the menu lies over it. (A game that stands still draws a frame only when something changes: the way in tells
   that it opens, not the time since the last frame) */
static void TakeScene(const char *where)
{
    BYTE *menu = PTRAT(GAME(MENU_A), 0);
    DWORD began = GetTickCount();
    if (!InterlockedExchange(&g_menu_opens, 0) || !menu || !menu[0x79] || I32AT(menu, KIND) != 2 || U32AT(GAME(STATE), 0) != 3 || U32AT(GAME(MODE), 0) != 4)
        return;
    g_scene_there = Take(g_scene_picture);
    if (g_told)
        Log("slots picture of the %s there=%d ms=%lu", where, g_scene_there, GetTickCount() - began);
}

/* in the place of the menus' painting. Under our window only the name of the game is seen */
static void OnMenuPaint(BYTE *menu)
{
    Kept was;
    __try
    {
        ULONGLONG now = GetTickCount64();
        /* (SlotsScene has done it already where the kit draws bars and words over the scene: before them) */
        if (g_menu_opens)
            TakeScene("menu");
        if (!g_window.form && now - g_menu_painted > 300 && I32AT(menu, KIND) == 2 && U32AT(GAME(MODE), 0) == 4)
            Marks(menu);
        if (!g_window.form)
            g_menu_painted = now;
        if ((g_window.form && g_window.menu == menu) || g_note || MenuShown())
        {
            int count = I32AT(menu, ITEMS), hover = I32AT(menu, HOVER);
            I32AT(menu, ITEMS) = I32AT(menu, HOVER) = 0;
            ((MenuFn)GAME(0x128F30))(menu);
            I32AT(menu, ITEMS) = count;
            I32AT(menu, HOVER) = hover;
            return;
        }
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("slots fault menu painting");
    }
    if (!More(menu))
    {
        ((MenuFn)GAME(0x128F30))(menu);
        return;
    }
    was.hover = I32AT(menu, HOVER);
    if (was.hover > MOST_ITEMS)
        I32AT(menu, HOVER) = 0;
    ((MenuFn)GAME(0x128F30))(menu);
    I32AT(menu, HOVER) = was.hover;
    Alone(menu, &was);
    ((MenuFn)GAME(0x128F30))(menu);
    Together(menu, &was);
}

static int OnMenuHit(BYTE *menu, int x, int y, BYTE **who, DWORD *cursor)
{
    int i = ((HitFn)GAME(0x128D80))(menu, x, y, who, cursor);
    if (i < 1 && More(menu) && !menu[COVERED])
    {
        Kept was;
        int one;
        Alone(menu, &was);
        one = ((HitFn)GAME(0x128D80))(menu, x, y, who, cursor);
        Together(menu, &was);
        if (one > 0)
            return MOST_ITEMS + one;
    }
    return i;
}

/* the controller goes down past the sixth */
static DWORD OnMenuKeys(BYTE *menu, DWORD what, float how)
{
    int at = I32AT(menu, HOVER);
    if (More(menu) && !(what & 0x700) && (what & 3) && (what & 0xF000) == 0x8000 && at >= MOST_ITEMS)
        return at < Items(menu) ? ((DWORD(*)(BYTE *, int))PTRAT(PTRAT(menu, 0), 0x128))(menu, at + 1) : 0;
    return ((KeysFn)GAME(0x128A70))(menu, what, how);
}

/* ------------------------------------------------------------------ the key's own save (the kit's test copy) */

void SlotsQuick(void)
{
    if (g_on)
        InterlockedExchange(&g_wanted, 1);
}

int SlotsShown(void)
{
    return g_window.form != NULL || MenuShown();
}

/* a game together leads this story into another's level: as it was before stays as what was played before */
void SlotsKeep(void)
{
    char name[17];
    if (!g_on || !Playing() || SavesNumber() < 1)
        return;
    HeroName(name);
    Folders();
    KeepBefore(SavesNumber(), name, NULL);
}

void SlotsScene(void)
{
    static BYTE picture[PICTURE_BYTES];
    wchar_t path[MAX_PATH];
    if (g_menu_opens)
        TakeScene("scene");
    if (!g_wanted)
        return;
    InterlockedExchange(&g_wanted, 0);
    if (!Take(picture))
        return;
    Folders();
    _snwprintf_s(path, MAX_PATH, _TRUNCATE, L"%s\\quick.bmp", g_folder);
    PictureWrite(path, picture);
}

/* ------------------------------------------------------------------ the way in */

/* one of the ways of a class of the game's; 0 — it is not where it should be */
static int Way(DWORD class_, int slot, DWORD was, void *ours)
{
    void **at = (void **)(GAME(class_) + slot);
    DWORD old;
    if (*at != (void *)GAME(was) || (ours && !VirtualProtect(at, 8, PAGE_READWRITE, &old)))
    {
        Log("slots off class=%lX way=%X", class_, slot);
        return 0;
    }
    if (ours)
    {
        *at = ours;
        VirtualProtect(at, 8, old, &old);
    }
    return 1;
}

static const struct { DWORD class_; int slot; DWORD was; void *ours; } Ways[] = {
    {CLASS_A, 0x140, 0x128580, (void *)OnMenu},     {CLASS_B, 0x140, 0x1248A0, (void *)OnEndMenu}, {CLASS_A, 0x190, 0x128F30, (void *)OnMenuPaint},
    {CLASS_B, 0x190, 0x128F30, (void *)OnMenuPaint}, {CLASS_A, 0x120, 0x128D80, (void *)OnMenuHit}, {CLASS_A, 0x150, 0x128A70, (void *)OnMenuKeys},
    {FORM, 0x1A0, 0x2F060, NULL},                    {FORM, 0xC8, 0x2C410, NULL},                  {FORM, 0xF8, 0x2B200, NULL},
};

/* in the main thread, which is the one that draws the menus */
static char Begin(void *data)
{
    int i;
    (void)data;
    for (i = 0; i < (int)(sizeof Ways / sizeof Ways[0]); i++)
        if (Ways[i].ours)
            Way(Ways[i].class_, Ways[i].slot, Ways[i].was, Ways[i].ours);
    g_on = 1;
    /* a menu that has been made already gets the items now */
    if (PTRAT(GAME(MENU_A), 0))
        ((MenuFn)GAME(0x128450))(PTRAT(GAME(MENU_A), 0));
    if (PTRAT(GAME(MENU_B), 0))
        ((MenuFn)GAME(0x128450))(PTRAT(GAME(MENU_B), 0));
    Log("slots on places=%d quick=%d levels=%d folder=%S", SLOTS, g_quick, g_level_count, wcsrchr(g_folder, L'\\') + 1);
    return 0;
}

void SlotsStart(BYTE *image, const wchar_t *dir)
{
    int i, ok = 1;
    if (!Load(dir))
        return;
    if (!SavesStart(image, dir) || !FormsReady(image) || !PlacesRight(image, Places, sizeof Places / sizeof Places[0], "slots"))
        return;
    for (i = 0; i < (int)(sizeof Ways / sizeof Ways[0]); i++)
        ok &= Way(Ways[i].class_, Ways[i].slot, Ways[i].was, NULL);
    if (!ok || !QueuesReady())
        return;
    FormClass(g_form, OnWindow);
    g_measure = (MenuFn)Detour(0x128450, 8, (void *)OnMeasured);
    g_escape = (EscapeFn)Detour(0x127320, 9, (void *)OnEscape);
    if (!g_measure || !g_escape)
    {
        Log("slots off page=none");
        return;
    }
    ((QueueFn)GAME(0x1A890))(GAME(MAIN_QUEUE), Begin, NULL);
}
