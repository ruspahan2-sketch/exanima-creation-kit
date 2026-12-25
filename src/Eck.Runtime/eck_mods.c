/*
 * The mods of this copy of the game, on and off (the user's point 83).
 *
 * The copy keeps the file of every mod it was made with in Mods\*.eckmod, and Mods\mods.txt says which are wanted and which are built in now (Eck.Core ModShelf writes it). The module reads the list, turns the
 * wishes and writes them down. The packages of the game cannot be changed while it runs: the kit's helper (the installer of mods, copied beside the files) waits till the game has ended, builds the copy anew
 * and starts it again. A mod that is nothing but a wish of the module's is switched at once.
 *
 *   eck-mods 1
 *   helper <tab> ExanimaModInstaller.exe
 *   seconds <tab> 34
 *   print <tab> 1a2b3c4d                         what the copy is built of, as a number: for the network
 *   ordered <tab> 1                              two of the mods in it change the same: the later one has won, another order is another copy
 *   mod <tab> on|off <tab> in|out <tab> id <tab> version <tab> sha-256 <tab> title in Russian <tab> in English <tab> author <tab> file <tab> rebuild|module|own <tab> feature|-
 *
 * UTF-8, line feeds. A line of another kind stays as it is.
 */
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <stdarg.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include "eck_runtime.h"
#include "eck_mods.h"

#define MOST_MODS 128
#define MOST_LINES 512
#define MOST_FILE 0x80000
#define FIELDS 12

static wchar_t g_dir[MAX_PATH], g_list[MAX_PATH], g_folder[MAX_PATH];
static char *g_file, *g_lines[MOST_LINES];
static int g_order[MOST_LINES];         /* how the lines stand in the file: of two mods that change the same the later one wins, and the one that is switched on last comes last */
static int g_line_count, g_there, g_seconds, g_ordered, g_trial;
static Mod g_mods[MOST_MODS];
static int g_count;
static DWORD g_print;
static wchar_t g_helper[128];
static ULONGLONG g_stamp;
static struct { char name[32]; void (*fn)(int on); } g_watch[8];
static int g_watches;

/* the letters of the game's font (Windows-1251) */
static void Letters(const char *utf, char *out, int size)
{
    static wchar_t wide[2048];
    int i;
    wide[0] = 0;
    MultiByteToWideChar(CP_UTF8, 0, utf, -1, wide, 2048);
    wide[2047] = 0;
    for (i = 0; wide[i]; i++)
        if (wide[i] < 32 && wide[i] != '\n')
            wide[i] = ' ';
    if (!WideCharToMultiByte(1251, 0, wide, -1, out, size, "?", NULL))
        out[size - 1] = 0;
}

static void Some(char *out, int size, const char *from) { strncpy_s(out, size, from, _TRUNCATE); }

static ULONGLONG Written(const wchar_t *path)
{
    WIN32_FILE_ATTRIBUTE_DATA a;
    return GetFileAttributesExW(path, GetFileExInfoStandard, &a) ? (ULONGLONG)a.ftLastWriteTime.dwHighDateTime << 32 | a.ftLastWriteTime.dwLowDateTime : 0;
}

/* a name of a file and nothing more: no way out of the folder */
static int Plain(const char *name)
{
    return name[0] && !strpbrk(name, "\\/:*?\"<>|") && strcmp(name, ".") && strcmp(name, "..");
}

static char *Whole(const wchar_t *path, long most)
{
    FILE *f;
    long n;
    char *all = NULL;
    if (_wfopen_s(&f, path, L"rb") || !f)
        return NULL;
    fseek(f, 0, SEEK_END);
    n = ftell(f);
    fseek(f, 0, SEEK_SET);
    if (n > 0 && n < most && (all = (char *)calloc(1, (size_t)n + 1)) != NULL)
        all[fread(all, 1, (size_t)n, f)] = 0;
    fclose(f);
    return all;
}

static int Read(void)
{
    char *all = Whole(g_list, MOST_FILE), *p, *end;
    int i;
    if (!all)
        return 0;
    p = all;
    if (!strncmp(p, "\xEF\xBB\xBF", 3))
        p += 3;
    if (strncmp(p, "eck-mods 1", 10) || (p[10] != '\r' && p[10] != '\n'))
    {
        Log("mods off file=not-ours-or-newer");
        free(all);
        return 0;
    }
    free(g_file);
    g_file = all;
    g_line_count = g_count = g_seconds = g_ordered = 0;
    g_print = 0;
    g_helper[0] = 0;
    for (; p && *p && g_line_count < MOST_LINES; p = end)
    {
        char copy[2048], *field[FIELDS], *t;
        int n;
        end = strchr(p, '\n');
        if (end)
            *end++ = 0;
        n = (int)strlen(p);
        if (n && p[n - 1] == '\r')
            p[n - 1] = 0;
        g_order[g_line_count] = g_line_count;
        g_lines[g_line_count++] = p;
        strncpy_s(copy, sizeof copy, p, _TRUNCATE);
        for (n = 0, t = copy; t && n < FIELDS; n++)
        {
            field[n] = t;
            if ((t = strchr(t, '\t')) != NULL)
                *t++ = 0;
        }
        if (n >= 2 && !strcmp(field[0], "helper") && Plain(field[1]))
            MultiByteToWideChar(CP_UTF8, 0, field[1], -1, g_helper, 128);
        else if (n >= 2 && !strcmp(field[0], "seconds"))
            g_seconds = max(0, min(3600, atoi(field[1])));
        else if (n >= 2 && !strcmp(field[0], "ordered"))
            g_ordered = field[1][0] == '1';
        else if (n >= 2 && !strcmp(field[0], "print"))
            g_print = strtoul(field[1], NULL, 16);
        else if (n >= 11 && !strcmp(field[0], "mod") && g_count < MOST_MODS)
        {
            Mod *m = &g_mods[g_count];
            memset(m, 0, sizeof *m);
            m->on = !strcmp(field[1], "on");
            m->in = !strcmp(field[2], "in");
            Some(m->id, sizeof m->id, field[3]);
            Some(m->version, sizeof m->version, field[4]);
            Some(m->sha, sizeof m->sha, field[5]);
            for (i = 0; i < 2; i++)
            {
                const char *title = field[6 + i][0] ? field[6 + i] : field[6][0] ? field[6] : field[9];
                Some(m->wide[i], sizeof m->wide[i], title);
                Letters(title, m->title[i], sizeof m->title[i]);
            }
            Letters(field[8], m->author, sizeof m->author);
            Some(m->file, sizeof m->file, field[9]);
            m->way = !strcmp(field[10], "module") ? MOD_MODULE : !strcmp(field[10], "own") ? MOD_OWN : MOD_BUILT;
            Some(m->feature, sizeof m->feature, n > 11 && strcmp(field[11], "-") ? field[11] : "");
            m->line = g_line_count - 1;
            g_count++;
        }
    }
    g_stamp = Written(g_list);
    return 1;
}

/* the whole file anew, beside it and then in its place */
static int Write(void)
{
    wchar_t beside[MAX_PATH];
    FILE *f;
    int i, k, ok = 1;
    _snwprintf_s(beside, MAX_PATH, _TRUNCATE, L"%s.new", g_list);
    if (_wfopen_s(&f, beside, L"wb") || !f)
        return 0;
    for (i = 0; i < g_line_count; i++)
    {
        const char *line = g_lines[g_order[i]], *rest;
        for (k = 0; k < g_count && g_mods[k].line != g_order[i]; k++)
            ;
        /* (behind the wish and what is built) */
        rest = k < g_count ? strchr(line + 4, '\t') : NULL;
        rest = rest ? strchr(rest + 1, '\t') : NULL;
        ok &= (rest ? fprintf(f, "mod\t%s\t%s%s\n", g_mods[k].on ? "on" : "off", g_mods[k].in ? "in" : "out", rest) : fprintf(f, "%s\n", line)) > 0;
    }
    ok &= fclose(f) == 0;
    if (!ok || !MoveFileExW(beside, g_list, MOVEFILE_REPLACE_EXISTING | MOVEFILE_WRITE_THROUGH))
    {
        Log("mods list not written, error %lu", GetLastError());
        DeleteFileW(beside);
        return 0;
    }
    g_stamp = Written(g_list);
    return 1;
}

void ModsStart(const wchar_t *dir)
{
    int i, on = 0;
    wcscpy_s(g_dir, MAX_PATH, dir);
    _snwprintf_s(g_folder, MAX_PATH, _TRUNCATE, L"%s\\Mods", dir);
    _snwprintf_s(g_list, MAX_PATH, _TRUNCATE, L"%s\\mods.txt", g_folder);
    g_trial = GetFileAttributesW(g_list) == INVALID_FILE_ATTRIBUTES;
    if (g_trial)
        _snwprintf_s(g_list, MAX_PATH, _TRUNCATE, L"%s\\eck_mods.txt", dir);
    g_there = Read();
    if (!g_there)
        return;
    for (i = 0; i < g_count; i++)
        on += g_mods[i].in;
    Log("mods %d, %d in, print %08lX", g_count, on, g_print);
}

int ModsThere(void) { return g_there; }
int ModsTrial(void) { return g_there && g_trial; }
int ModsCount(void) { return g_count; }
const Mod *ModAt(int i) { return i >= 0 && i < g_count ? &g_mods[i] : NULL; }
int ModsSeconds(void) { return g_seconds; }
DWORD ModsPrint(void) { return g_print; }

int ModsSwitch(int i)
{
    Mod *m = i >= 0 && i < g_count ? &g_mods[i] : NULL;
    int k, j, later = 0;
    if (!m || m->way == MOD_OWN)
        return 0;
    m->on = !m->on;
    if (m->on)
    {
        /* (what the window shows stays where it is) */
        for (k = 0; k < g_line_count && g_order[k] != m->line; k++)
            ;
        for (; k + 1 < g_line_count; k++)
        {
            g_order[k] = g_order[k + 1];
            for (j = 0; j < g_count; j++)
                later |= g_mods[j].line == g_order[k] && g_mods[j].in && g_mods[j].way == MOD_BUILT;
        }
        g_order[g_line_count - 1] = m->line;
        /* it stood before another, and that matters: in another order it is to be built in anew */
        if (g_ordered && later && m->way == MOD_BUILT)
            m->in = 0;
    }
    if (m->way == MOD_MODULE)
        m->in = m->on;
    if (!Write())
    {
        m->on = !m->on;
        if (m->way == MOD_MODULE)
            m->in = m->on;
        return 0;
    }
    Log("mods %s %s", m->id, m->on ? "on" : "off");
    for (k = 0; k < g_watches && m->way == MOD_MODULE; k++)
        if (!strcmp(g_watch[k].name, m->feature))
            g_watch[k].fn(m->on);
    return 1;
}

int ModsWaiting(void)
{
    int i, n = 0;
    for (i = 0; i < g_count; i++)
        n += g_mods[i].way == MOD_BUILT && g_mods[i].on != g_mods[i].in;
    return n;
}

int ModsFeature(const char *name)
{
    int i;
    for (i = 0; i < g_count; i++)
        if (g_mods[i].way == MOD_MODULE && !strcmp(g_mods[i].feature, name))
            return g_mods[i].on;
    return -1;
}

void ModsWatch(const char *name, void (*fn)(int on))
{
    if (g_watches < 8)
    {
        Some(g_watch[g_watches].name, sizeof g_watch[0].name, name);
        g_watch[g_watches++].fn = fn;
    }
}

/* ------------------------------------------------------------------ the helper */

static int Runs(const wchar_t *words, HANDLE *process)
{
    wchar_t exe[MAX_PATH], line[2048];
    STARTUPINFOW how;
    PROCESS_INFORMATION it;
    if (!g_helper[0])
        return 0;
    _snwprintf_s(exe, MAX_PATH, _TRUNCATE, L"%s\\%s", g_folder, g_helper);
    if (GetFileAttributesW(exe) == INVALID_FILE_ATTRIBUTES)
    {
        Log("mods helper is not there");
        return 0;
    }
    _snwprintf_s(line, 2048, _TRUNCATE, L"\"%s\" %s", exe, words);
    memset(&how, 0, sizeof how);
    how.cb = sizeof how;
    if (!CreateProcessW(exe, line, NULL, NULL, FALSE, 0, NULL, g_folder, &how, &it))
    {
        Log("mods helper does not start, error %lu", GetLastError());
        return 0;
    }
    CloseHandle(it.hThread);
    if (process)
        *process = it.hProcess;
    else
        CloseHandle(it.hProcess);
    return 1;
}

static HANDLE g_building, g_ready;      /* the helper that builds the copy; its word that nothing stands against it */

static void Settled(void)
{
    if (g_building)
        CloseHandle(g_building);
    if (g_ready)
        CloseHandle(g_ready);
    g_building = g_ready = NULL;
}

int ModsApply(int russian)
{
    wchar_t words[1024], name[64];
    ModsCancel();
    _snwprintf_s(name, 64, _TRUNCATE, L"Local\\eck-mods-%lu-%lu", GetCurrentProcessId(), GetTickCount());
    g_ready = CreateEventW(NULL, TRUE, FALSE, name);
    _snwprintf_s(words, 1024, _TRUNCATE, L"--apply \"%s\" --run --wait %lu --ready %s --language %s", g_dir, GetCurrentProcessId(), name, russian ? L"ru" : L"en");
    if (g_ready && Runs(words, &g_building))
        return 1;
    Settled();
    return 0;
}

int ModsReady(void)
{
    int is = 0;
    if (!g_building || WaitForSingleObject(g_building, 0) != WAIT_TIMEOUT)
        is = -1;
    else if (WaitForSingleObject(g_ready, 0) == WAIT_OBJECT_0)
        is = 1;
    if (is)
    {
        Log("mods %s", is > 0 ? "are applied: the game ends" : "cannot be applied");
        Settled();
    }
    return is;
}

/* (till its word it has written nothing) */
void ModsCancel(void)
{
    if (g_building)
        TerminateProcess(g_building, 1);
    Settled();
}

int ModsLook(int russian)
{
    static HANDLE looking;
    static DWORD told;
    wchar_t mask[MAX_PATH], words[1024];
    WIN32_FIND_DATAW d;
    HANDLE f;
    DWORD more = 0;
    int i, there;
    if (!g_there)
        return 0;
    if (looking)
    {
        if (WaitForSingleObject(looking, 0) == WAIT_TIMEOUT)
            return 1;
        CloseHandle(looking);
        looking = NULL;
        Read();
        Log("mods %d in the list", g_count);
        return 0;
    }
    /* (somebody else may have written the list) */
    if (Written(g_list) != g_stamp)
        Read();
    if (!g_helper[0])
        return 0;
    /* (one whose file has been taken out of the folder leaves the list too) */
    for (i = 0; i < g_count; i++)
        if (g_mods[i].way == MOD_BUILT && !g_mods[i].in && Plain(g_mods[i].file) && strcmp(g_mods[i].file, "-"))
        {
            wchar_t name[160];
            MultiByteToWideChar(CP_UTF8, 0, g_mods[i].file, -1, name, 160);
            _snwprintf_s(mask, MAX_PATH, _TRUNCATE, L"%s\\%s", g_folder, name);
            if (GetFileAttributesW(mask) == INVALID_FILE_ATTRIBUTES)
                more = more * 31 + (DWORD)i + 7;
        }
    _snwprintf_s(mask, MAX_PATH, _TRUNCATE, L"%s\\*.eckmod", g_folder);
    f = FindFirstFileW(mask, &d);
    for (there = f != INVALID_HANDLE_VALUE; there; there = FindNextFileW(f, &d))
    {
        char name[512];
        name[0] = 0;
        WideCharToMultiByte(CP_UTF8, 0, d.cFileName, -1, name, sizeof name, NULL, NULL);
        for (i = 0; i < g_count && _stricmp(g_mods[i].file, name); i++)
            ;
        if (i == g_count)
            more = more * 31 + d.ftLastWriteTime.dwLowDateTime + d.nFileSizeLow + 1;
    }
    if (f != INVALID_HANDLE_VALUE)
        FindClose(f);
    /* (the same files are looked at once: one of them may be no mod at all) */
    if (!more || more == told)
        return 0;
    told = more;
    _snwprintf_s(words, 1024, _TRUNCATE, L"--list \"%s\" --language %s", g_dir, russian ? L"ru" : L"en");
    return Runs(words, &looking);
}

const char *ModsNote(int russian)
{
    static char said[1200];
    wchar_t path[MAX_PATH];
    char *all, *p, *second;
    _snwprintf_s(path, MAX_PATH, _TRUNCATE, L"%s\\note.txt", g_folder);
    if (!g_there || (all = Whole(path, 0x4000)) == NULL)
        return NULL;
    p = strncmp(all, "\xEF\xBB\xBF", 3) ? all : all + 3;
    if ((second = strchr(p, '\n')) != NULL)
        *second++ = 0;
    Letters(russian || !second || !*second ? p : second, said, sizeof said);
    free(all);
    DeleteFileW(path);
    return said[0] ? said : NULL;
}

void ModsFolder(void)
{
    wchar_t line[MAX_PATH + 32], windows[MAX_PATH], exe[MAX_PATH];
    STARTUPINFOW how;
    PROCESS_INFORMATION it;
    CreateDirectoryW(g_folder, NULL);
    if (!GetWindowsDirectoryW(windows, MAX_PATH))
        return;
    _snwprintf_s(exe, MAX_PATH, _TRUNCATE, L"%s\\explorer.exe", windows);
    _snwprintf_s(line, MAX_PATH + 32, _TRUNCATE, L"\"%s\" \"%s\"", exe, g_folder);
    memset(&how, 0, sizeof how);
    how.cb = sizeof how;
    if (CreateProcessW(exe, line, NULL, NULL, FALSE, 0, NULL, windows, &how, &it))
    {
        CloseHandle(it.hThread);
        CloseHandle(it.hProcess);
    }
}

/* ------------------------------------------------------------------ what is played here, for the network */

#define TOLD 5          /* the fields of a line: the id, the version, eight letters of the sum, the title in Russian, in English */

const char *ModsAbout(void)
{
    static char about[5800];
    int i, n = 0;
    about[0] = 0;
    for (i = 0; i < g_count; i++)
        if (g_mods[i].in && g_mods[i].way != MOD_MODULE)
        {
            int k = _snprintf_s(about + n, sizeof about - n, _TRUNCATE, "%s\t%s\t%.8s\t%s\t%s\n", g_mods[i].id, g_mods[i].version, g_mods[i].sha, g_mods[i].wide[0], g_mods[i].wide[1]);
            if (k < 0)
            {
                /* (more than goes into a greeting: the number tells them apart all the same) */
                about[n] = 0;
                break;
            }
            n += k;
        }
    return about;
}

typedef struct { char id[64], version[32], sha[12], title[96]; int met; } Theirs;

static int Listed(const char *text, int russian, Theirs *list, int most)
{
    int n = 0;
    while (*text && n < most)
    {
        char line[600], *field[TOLD], *t = line;
        const char *end = strchr(text, '\n');
        int k = 0, size = end ? (int)(end - text) : (int)strlen(text);
        strncpy_s(line, sizeof line, text, min(size, (int)sizeof line - 1));
        text += size + (end != NULL);
        for (; t && k < TOLD; k++)
        {
            field[k] = t;
            if ((t = strchr(t, '\t')) != NULL)
                *t++ = 0;
        }
        if (k < TOLD)
            continue;
        memset(&list[n], 0, sizeof *list);
        Some(list[n].id, sizeof list[n].id, field[0]);
        Some(list[n].version, sizeof list[n].version, field[1]);
        Some(list[n].sha, sizeof list[n].sha, field[2]);
        Letters(field[russian ? 3 : 4], list[n].title, sizeof list[n].title);
        n++;
    }
    return n;
}

static void Adds(char *out, int size, const char *utf, ...)
{
    char format[400], one[700];
    va_list args;
    Letters(utf, format, sizeof format);
    va_start(args, utf);
    _vsnprintf_s(one, sizeof one, _TRUNCATE, format, args);
    va_end(args);
    strncat_s(out, size, one, _TRUNCATE);
}

void ModsDiffer(const char *theirs, int russian, char *out, int size)
{
    static Theirs his[MOST_MODS], mine[MOST_MODS];
    int n = Listed(theirs, russian, his, MOST_MODS), m = Listed(ModsAbout(), russian, mine, MOST_MODS), i, k, said = 0, pass;
    out[0] = 0;
    /* (which of them comes later decides where two change the same: the copies differ) */
    for (i = 0; i < n && n == m; i++)
        for (k = 0; k < m; k++)
            said += !_stricmp(his[i].id, mine[k].id) && !strcmp(his[i].version, mine[k].version) && !strcmp(his[i].sha, mine[k].sha);
    if (n && n == m && said == n)
    {
        Adds(out, size, russian ? "Моды те же, но стоят в другом порядке. Выключите их и включите по одному, как у хозяина:" : "The mods are the same, but they stand in another order. Switch them off and on one by one as the host has them:");
        for (i = 0; i < n; i++)
            Adds(out, size, "%s %s", i ? "," : "", his[i].title);
        strncat_s(out, size, ".\n", _TRUNCATE);
        return;
    }
    if (!n && m)
        Adds(out, size, russian ? "Хозяин играет без модов, а у вас они включены.\n" : "The host plays without mods, and yours are on.\n");
    else if (n && !m)
        Adds(out, size, russian ? "Хозяин играет с модами, а у вас они выключены.\n" : "The host plays with mods, and yours are off.\n");
    else
        Adds(out, size, russian ? "У хозяина другие моды.\n" : "The host has other mods.\n");
    /* what of his is off here, what there is not at all, what is too much here, what is of another version */
    for (pass = 0; pass < 4; pass++)
    {
        int any = 0, over = pass == 2;
        for (i = 0; i < (over ? m : n); i++)
        {
            const Theirs *a = over ? &mine[i] : &his[i], *b = NULL;
            int known = 0;
            for (k = 0; k < (over ? n : m); k++)
                if (!_stricmp(a->id, (over ? his : mine)[k].id))
                    b = &(over ? his : mine)[k];
            for (k = 0; k < g_count; k++)
                known |= !_stricmp(a->id, g_mods[k].id);
            if (pass == 3 ? !b || (!strcmp(a->version, b->version) && !strcmp(a->sha, b->sha)) : b != NULL || (pass == 0 && !known) || (pass == 1 && known))
                continue;
            if (!any++)
                Adds(out, size, pass == 0 ? (russian ? "Включите: " : "Switch on: ") : pass == 1 ? (russian ? "У вас нет: " : "You do not have: ") : over ? (russian ? "Выключите: " : "Switch off: ") :
                     (russian ? "Другая версия: " : "Another version: "));
            else
                strncat_s(out, size, ", ", _TRUNCATE);
            Adds(out, size, "%s %s", a->title, a->version);
            if (pass == 3)
                Adds(out, size, russian ? " (у вас %s)" : " (yours is %s)", b->version);
        }
        if (any)
            strncat_s(out, size, ".\n", _TRUNCATE);
    }
}
