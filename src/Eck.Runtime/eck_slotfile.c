/*
 * The files of the places for the saves: see eck_slotfile.h, eck_slots.c. Nothing of the game is touched here.
 *
 * A save is a package: 0xDA7AEA02, how many parts, for each its place, its size and its name in sixteen letters. The part «#playerdata» begins with 0x6F5AEA14 (or
 * more), the name of the level (+4), where he stands (+0x14), the seconds played (+0x2C) — CopySaves.cs of the kit reads the same.
 *
 * Every file is written beside its place and renamed into it. The words come last: when their size is not that of the save, something broke off between, and they are
 * not believed.
 */
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <stdio.h>
#include <string.h>
#include "eck_runtime.h"
#include "eck_slotfile.h"

#define PACKAGE 0xDA7AEA02
#define PLAYER_DATA 0x6F5AEA14

static void Path(wchar_t *to, const wchar_t *folder, const wchar_t *name, const wchar_t *kind)
{
    _snwprintf_s(to, MAX_PATH, _TRUNCATE, L"%s\\%s%s", folder, name, kind);
}

int FileThere(const wchar_t *path)
{
    DWORD a = GetFileAttributesW(path);
    return a != INVALID_FILE_ATTRIBUTES && !(a & FILE_ATTRIBUTE_DIRECTORY);
}

static DWORD SizeOf(const wchar_t *path)
{
    WIN32_FILE_ATTRIBUTE_DATA a;
    return GetFileAttributesExW(path, GetFileExInfoStandard, &a) ? a.nFileSizeLow : 0;
}

static HANDLE Open(const wchar_t *path)
{
    /* (the game keeps the save that is played open for writing) */
    return CreateFileW(path, GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, NULL, OPEN_EXISTING, 0, NULL);
}

static int ReadAt(HANDLE f, DWORD at, void *to, DWORD size)
{
    DWORD n = 0;
    return SetFilePointer(f, at, NULL, FILE_BEGIN) == at && ReadFile(f, to, size, &n, NULL) && n == size;
}

int SaveRead(const wchar_t *path, SlotInfo *info)
{
    HANDLE f = Open(path);
    DWORD head[2], i, all;
    int found = 0;
    if (f == INVALID_HANDLE_VALUE)
        return 0;
    info->been = 0;
    all = GetFileSize(f, NULL);
    if (ReadAt(f, 0, head, 8) && head[0] == PACKAGE && head[1] > 0 && head[1] <= 256)
        for (i = 0; i < head[1]; i++)
        {
            struct { DWORD at, size; char name[16]; } part;
            struct { DWORD magic; char level[16]; DWORD rest[6]; int played; } data;
            /* (a file that is cut off has parts beyond its end) */
            if (!ReadAt(f, 8 + i * 24, &part, sizeof part) || part.at > all || part.size > all - part.at)
            {
                found = 0;
                break;
            }
            /* (a level by its name) */
            if (part.name[0] && part.name[0] != '#' && part.size && info->been < MOST_GROUNDS)
            {
                memcpy(info->levels[info->been], part.name, 16);
                info->levels[info->been++][15] = 0;
            }
            if (found || strncmp(part.name, "#playerdata", 16) || part.size < sizeof data || !ReadAt(f, part.at, &data, sizeof data) || data.magic < PLAYER_DATA)
                continue;
            memcpy(info->level, data.level, 16);
            info->level[16] = 0;
            info->played = data.played;
            found = info->level[0] != 0;
        }
    CloseHandle(f);
    return found;
}

/* ------------------------------------------------------------------ writing */

static int WriteWhole(const wchar_t *path, const void *head, DWORD head_size, const void *data, DWORD size)
{
    HANDLE f = CreateFileW(path, GENERIC_WRITE, 0, NULL, CREATE_ALWAYS, FILE_ATTRIBUTE_NORMAL, NULL);
    DWORD n = 0, m = 0;
    int ok;
    if (f == INVALID_HANDLE_VALUE)
        return 0;
    ok = WriteFile(f, head, head_size, &n, NULL) && n == head_size && (!size || (WriteFile(f, data, size, &m, NULL) && m == size)) && FlushFileBuffers(f);
    CloseHandle(f);
    return ok;
}

static int Into(const wchar_t *from, const wchar_t *to)
{
    /* (a scanner of viruses may hold a new file for a moment) */
    int i;
    for (i = 0; i < 20; i++)
    {
        if (MoveFileExW(from, to, MOVEFILE_REPLACE_EXISTING | MOVEFILE_WRITE_THROUGH))
            return 1;
        Sleep(25);
    }
    return 0;
}

int FileOver(const wchar_t *from, const wchar_t *to)
{
    wchar_t beside[MAX_PATH];
    HANDLE f;
    DWORD size = SizeOf(from);
    _snwprintf_s(beside, MAX_PATH, _TRUNCATE, L"%s.new", to);
    if (!size || !CopyFileW(from, beside, FALSE))
        return 0;
    SetFileAttributesW(beside, FILE_ATTRIBUTE_NORMAL);
    f = CreateFileW(beside, GENERIC_WRITE, FILE_SHARE_READ, NULL, OPEN_EXISTING, 0, NULL);
    if (f != INVALID_HANDLE_VALUE)
    {
        FlushFileBuffers(f);
        CloseHandle(f);
    }
    if (SizeOf(beside) == size && Into(beside, to))
        return 1;
    DeleteFileW(beside);
    return 0;
}

#pragma pack(push, 1)
typedef struct
{
    WORD mark;
    DWORD size, none, at, head;
    int w, h;
    WORD planes, bits;
    DWORD packed, bytes, x, y, colours, used;
} BmpHead;
#pragma pack(pop)

int PictureWrite(const wchar_t *path, const BYTE *picture)
{
    BmpHead h;
    memset(&h, 0, sizeof h);
    h.mark = 0x4D42;
    h.size = sizeof h + PICTURE_BYTES;
    h.at = sizeof h;
    h.head = 40;
    h.w = PICTURE_W;
    h.h = PICTURE_H;
    h.planes = 1;
    h.bits = 24;
    h.bytes = PICTURE_BYTES;
    return WriteWhole(path, &h, sizeof h, picture, PICTURE_BYTES);
}

int PictureRead(const wchar_t *path, BYTE *picture)
{
    HANDLE f = Open(path);
    BmpHead h;
    int ok;
    if (f == INVALID_HANDLE_VALUE)
        return 0;
    ok = ReadAt(f, 0, &h, sizeof h) && h.mark == 0x4D42 && h.w == PICTURE_W && h.h == PICTURE_H && h.bits == 24 && !h.packed && h.at >= sizeof h && h.at < 4096 && ReadAt(f, h.at, picture, PICTURE_BYTES);
    CloseHandle(f);
    return ok;
}

static int WriteWords(const wchar_t *folder, const wchar_t *name, const SlotInfo *info)
{
    wchar_t fresh[MAX_PATH], to[MAX_PATH], save[MAX_PATH];
    char words[2048];
    int n, i;
    Path(save, folder, name, L".rsg");
    n = _snprintf_s(words, sizeof words, _TRUNCATE, "eck-slot 1\r\nnumber %d\r\nlevel %s\r\nname %s\r\nplayed %d\r\nsaved %04d-%02d-%02d %02d:%02d:%02d\r\nsize %lu\r\n", info->number, info->level, info->name,
                    info->played, info->when.wYear, info->when.wMonth, info->when.wDay, info->when.wHour, info->when.wMinute, info->when.wSecond, SizeOf(save));
    for (i = 0; i < info->grounds && n > 0; i++)
        n += _snprintf_s(words + n, sizeof words - n, _TRUNCATE, "ground %s %08lX\r\n", info->ground[i].level, info->ground[i].hash);
    Path(fresh, folder, name, L".txt.new");
    Path(to, folder, name, L".txt");
    if (n > 0 && WriteWhole(fresh, words, n, NULL, 0) && Into(fresh, to))
        return 1;
    DeleteFileW(fresh);
    return 0;
}

int SlotWrite(const wchar_t *folder, const wchar_t *name, const wchar_t *save, const wchar_t *of, const SlotInfo *info, const BYTE *picture)
{
    wchar_t fresh[MAX_PATH], to[MAX_PATH], beside[MAX_PATH];
    SlotInfo look, told = *info;
    CreateDirectoryW(folder, NULL);
    /* the save itself beside its place: whole, and one that can be read */
    Path(fresh, folder, name, L".rsg.new");
    Path(to, folder, name, L".rsg");
    if (!CopyFileW(save, fresh, FALSE) || SizeOf(fresh) == 0 || SizeOf(fresh) != SizeOf(save) || !SaveRead(fresh, &look))
    {
        Log("slots cannot copy the save, error %lu", GetLastError());
        DeleteFileW(fresh);
        return 0;
    }
    /* (from here on what was there goes: the words first, they are of the old one) */
    Path(beside, folder, name, L".txt");
    DeleteFileW(beside);
    if (!Into(fresh, to))
    {
        Log("slots cannot put the save in its place, error %lu", GetLastError());
        DeleteFileW(fresh);
        return 0;
    }
    Path(beside, folder, name, L".bmp");
    if (!picture || !PictureWrite(beside, picture))
        DeleteFileW(beside);
    Path(beside, folder, name, L".json");
    if (!of || !FileOver(of, beside))
        DeleteFileW(beside);
    memcpy(told.level, look.level, sizeof told.level);
    told.played = look.played;
    WriteWords(folder, name, &told);
    return 1;
}

int SlotDrop(const wchar_t *folder, const wchar_t *name)
{
    static const wchar_t *const kinds[] = {L".txt", L".rsg", L".bmp", L".json"};
    wchar_t path[MAX_PATH];
    int i, ok = 1;
    for (i = 0; i < 4; i++)
    {
        Path(path, folder, name, kinds[i]);
        if (FileThere(path) && !DeleteFileW(path))
            ok = 0;
    }
    return ok;
}

/* ------------------------------------------------------------------ reading */

int SlotRead(const wchar_t *folder, const wchar_t *name, SlotInfo *info)
{
    wchar_t path[MAX_PATH], beside[MAX_PATH];
    WIN32_FILE_ATTRIBUTE_DATA a;
    FILETIME local;
    char line[256];
    FILE *f;
    memset(info, 0, sizeof *info);
    Path(path, folder, name, L".rsg");
    if (!SaveRead(path, info))
        return 0;
    info->full = 1;
    info->number = 1;
    if (GetFileAttributesExW(path, GetFileExInfoStandard, &a) && FileTimeToLocalFileTime(&a.ftLastWriteTime, &local))
        FileTimeToSystemTime(&local, &info->when);
    Path(beside, folder, name, L".txt");
    if (!_wfopen_s(&f, beside, L"rb") && f)
    {
        SlotInfo told = *info;
        DWORD size = 0;
        int ours = fgets(line, sizeof line, f) && !strncmp(line, "eck-slot 1", 10);
        while (ours && fgets(line, sizeof line, f))
        {
            int y, mo, d, h, mi, s;
            line[strcspn(line, "\r\n")] = 0;
            if (sscanf_s(line, "number %d", &told.number) == 1 || sscanf_s(line, "size %lu", &size) == 1)
                continue;
            if (told.grounds < MOST_GROUNDS && sscanf_s(line, "ground %15s %lX", told.ground[told.grounds].level, (unsigned)sizeof told.ground[0].level, &told.ground[told.grounds].hash) == 2)
                told.grounds++;
            else if (!strncmp(line, "name ", 5))
                strncpy_s(told.name, sizeof told.name, line + 5, _TRUNCATE);
            else if (sscanf_s(line, "saved %d-%d-%d %d:%d:%d", &y, &mo, &d, &h, &mi, &s) == 6)
            {
                told.when.wYear = (WORD)y, told.when.wMonth = (WORD)mo, told.when.wDay = (WORD)d;
                told.when.wHour = (WORD)h, told.when.wMinute = (WORD)mi, told.when.wSecond = (WORD)s;
            }
        }
        fclose(f);
        if (ours && size == SizeOf(path) && told.number > 0 && told.number < 1000)
        {
            *info = told;
            info->told = 1;
        }
    }
    return 1;
}

int SlotNumber(const wchar_t *folder, const wchar_t *name, const char *hero, int was, int number)
{
    SlotInfo info;
    if (!SlotRead(folder, name, &info) || !info.told || info.number != was || strcmp(info.name, hero))
        return 0;
    info.number = number;
    return WriteWords(folder, name, &info);
}
