/*
 * What the module's parts keep in the saves of the game: which events of a level have happened (eck_abilities.c, 0.9.53), what a trader has and how much money the player has (eck_trade.c, 0.9.72), which
 * torches the water has put out (eck_water.c, 0.9.72).
 *
 * A save is a package of parts by names of 16 letters. The game writes the player's data by a function whose pointer the keeper of its saves has (+0x40), reads it by another one (+0x38), and calls a
 * third (0x4EFFD0) when a new story has begun: ours come after them. So the parts go wherever a save goes: into the checkpoint, through F9, into another slot.
 */
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <string.h>
#include "eck_game.h"
#include "eck_keep.h"

#define STORY 0x4F0C00        /* the keeper of the story's saves: +0x38 reads the player's data, +0x40 writes them */
#define NEW_STORY 0x4EFFD0    /* pointer to what a new game calls when it has begun */
#define SAVE_FILE 0x4F0CA0    /* the save that is open: a package of parts by names of 16 letters */
#define MODE 0x2B7540         /* 4 — a story */
#define MOST 8

static const Site Places[] = {
    {"ReadPart", 0x26FD10, 24, "53 57 56 41 54 41 55 41 56 41 57 48 8D 64 24 D0 49 89 CE 49 89 D7 4C 89"},
    {"WritePart", 0x26FE80, 24, "53 57 56 41 54 41 55 41 56 48 8D 64 24 C8 48 89 CE 48 89 D7 4C 89 C3 48"},
    {"Resize", 0x21260, 24, "53 57 56 41 54 41 55 48 8D 64 24 E0 48 89 CB 89 D6 40 30 FF 8B 43 10 83"},
};

static const KeptPart *g_parts[MOST];
static volatile LONG g_count;
static __int64 (*g_read_story)(DWORD which);
static void (*g_write_story)(void);
static void (*g_new_story)(void);

static void NameOf(const KeptPart *part, char name[16])
{
    memset(name, 0, 16);
    memcpy(name, part->name, min(strlen(part->name), 15));
}

static void WriteStory(void)
{
    int i;
    g_write_story();
    for (i = 0; i < g_count; i++)
    {
        const KeptPart *part = g_parts[i];
        DWORD *words = (DWORD *)HeapAlloc(GetProcessHeap(), HEAP_ZERO_MEMORY, (part->most + 1) * 4);
        if (!words)
            continue;
        __try
        {
            struct { void *data; __int64 size; } what;
            char name[16];
            int n = part->write(words + 1);
            if (n > 0 && n <= part->most)
            {
                NameOf(part, name);
                words[0] = part->magic;
                what.data = words;
                what.size = (n + 1) * 4;
                ((char (*)(BYTE *, const char *, void *))GAME(0x26FE80))(PTRAT(GAME(SAVE_FILE), 0), name, &what);
            }
        }
        __except (EXCEPTION_EXECUTE_HANDLER)
        {
            Log("keep fault write %s", part->name);
        }
        HeapFree(GetProcessHeap(), 0, words);
    }
}

static void ReadOne(const KeptPart *part)
{
    __try
    {
        struct { DWORD *data; DWORD size, room, flags, rest; } got;
        char name[16];
        memset(&got, 0, sizeof got);
        NameOf(part, name);
        if ((char)((char (*)(BYTE *, const char *, void *))GAME(0x26FD10))(PTRAT(GAME(SAVE_FILE), 0), name, &got) && got.data && got.size >= 8 && got.data[0] == part->magic)
            part->read(got.data + 1, min((int)(got.size / 4) - 1, part->most));
        else
            part->read(NULL, 0);
        ((char (*)(void *, DWORD))GAME(0x21260))(&got, 0);
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("keep fault read %s", part->name);
    }
}

static __int64 ReadStory(DWORD which)
{
    __int64 done = g_read_story(which);
    int i;
    /* 0 — the menu looks who is in the save */
    if (!which || done != 1)
        return done;
    for (i = 0; i < g_count; i++)
        ReadOne(g_parts[i]);
    return done;
}

static void NewStory(void)
{
    int i;
    g_new_story();
    for (i = 0; i < g_count; i++)
        g_parts[i]->anew();
}

int KeepWith(const KeptPart *part)
{
    BYTE *story = PTRAT(GAME(STORY), 0);
    if (g_count >= MOST)
        return 0;
    if (!g_count)
    {
        if (!PlacesRight(g_image, Places, sizeof Places / sizeof Places[0], "keep"))
            return 0;
        if (!story || PTRAT(story, 0x38) != GAME(0x182850) || PTRAT(story, 0x40) != GAME(0x182D10) || PTRAT(GAME(NEW_STORY), 0) != GAME(0x17C7E0))
        {
            Log("keep off: %s is not kept in saves", part->name);
            return 0;
        }
        *(void **)&g_read_story = PTRAT(story, 0x38);
        *(void **)&g_write_story = PTRAT(story, 0x40);
        *(void **)&g_new_story = PTRAT(GAME(NEW_STORY), 0);
        PTRAT(story, 0x38) = (BYTE *)ReadStory;
        PTRAT(story, 0x40) = (BYTE *)WriteStory;
        PTRAT(GAME(NEW_STORY), 0) = (BYTE *)NewStory;
    }
    g_parts[g_count] = part;
    InterlockedIncrement(&g_count);
    /* a copy of the game that goes on from a save at once has opened it before the module was here (0.9.72: its events that happen once in a game happened again) */
    if (U32AT(GAME(MODE), 0) == 4 && PTRAT(GAME(SAVE_FILE), 0))
        ReadOne(part);
    return 1;
}
