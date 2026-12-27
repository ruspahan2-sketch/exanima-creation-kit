/*
 * «СЕТЕВАЯ ИГРА» and «МОДЫ» in the menus of the game (the user's points 82, 83).
 *
 * The network: one window where a game together is opened or found, another where those who are in are seen. Whoever opens it, and whoever comes, then begins a story of his own or goes on with one, by the
 * game's own items; the network (eck_net.c) brings the guests to where the host is. The game together ends with this window closed before a story has begun, or when its player is back in the first menu. While
 * a story is played together its menu has the item too: who is in, the address, the way out.
 *
 * The mods: the list of eck_mods.c, a click turns a wish. What the packages of the game are made of cannot be changed while it runs: «Применить» lets the kit's helper build the copy anew and start it again.
 *
 * The windows are the game's own (eck_form.c), the letters are painted over them. What the player has typed last is kept in Userdata\eck_together.txt, in the letters of the game's font.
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

/* ------------------------------------------------------------------ words */

enum
{
    W_NET, W_MODS, W_NET_TITLE, W_MODS_TITLE, W_BACK, W_CANCEL, W_NAME, W_OPEN_HEAD, W_OPEN_TEXT, W_PORT, W_OPEN, W_JOIN_HEAD, W_ADDRESS, W_JOIN, W_NEAR, W_NEAR_NONE, W_RECENT, W_SAME, W_OTHER, W_OF,
    W_HOSTED, W_FAR, W_GOING, W_TRY, W_JOINED, W_PLAYERS, W_THE_HOST, W_YOU, W_TRIP, W_HOST_NEXT, W_GUEST_NEXT, W_NEW, W_ON_WITH, W_STOP, W_LEAVE, W_LOST, W_NO_PLAYER,
    W_TAKEN, W_SILENT, W_FULL, W_VERSION, W_BAD_ADDRESS, W_BAD_PORT, W_GONE, W_NOT_IN, W_NO_NET,
    W_NO_MODS, W_CLICK, W_ANEW, W_SECONDS, W_APPLY, W_FOLDER, W_IS_ON, W_IS_OFF, W_WILL_ON, W_WILL_OFF, W_OWN, W_BY, W_READING, W_CHECKING, W_NO_HELPER, W_NOT_WRITTEN, W_BEFORE, W_NEXT, W_GO_ON, W_OPEN_MODS, W_YES, W_NO, W_OK, W_TRIAL, W_PLAYING,
    WORDS
};
static const struct { const char *russian, *english; } Words[WORDS] = {
    {"СЕТЕВАЯ ИГРА", "MULTIPLAYER"},
    {"МОДЫ", "MODS"},
    {"Сетевая игра", "Multiplayer"},
    {"Моды", "Mods"},
    {"Назад", "Back"},
    {"Отмена", "Cancel"},
    {"Ваше имя", "Your name"},
    {"Создать игру", "Host a game"},
    {"Друзья войдут к вам по адресу вашего компьютера.", "Your friends join by your computer's address."},
    {"Порт", "Port"},
    {"Создать", "Host"},
    {"Присоединиться к игре", "Join a game"},
    {"Адрес хозяина", "Host's address"},
    {"Войти", "Join"},
    {"Игры рядом и недавние адреса", "Nearby games and recent addresses"},
    {"В домашней сети игр пока не видно.", "No games found on the home network yet."},
    {"недавно", "recent"},
    {"моды те же", "same mods"},
    {"другие моды", "other mods"},
    {"%d из %d", "%d of %d"},
    {"Игра открыта. Скажите друзьям адрес:", "The game is open. Tell your friends the address:"},
    {"Через интернет: откройте порт %d (TCP и UDP) в роутере или войдите с друзьями в одну сеть Radmin VPN, Hamachi, ZeroTier.",
     "Over the internet: open port %d (TCP and UDP) in your router, or join the same Radmin VPN, Hamachi or ZeroTier network as your friends."},
    {"Подключаюсь к %s", "Connecting to %s"},
    {"Пока никто не отвечает, пробую снова.", "No answer yet, trying again."},
    {"Вы в игре. Хозяин — %s.", "You are in. The host is %s."},
    {"Игроки: %d из %d", "Players: %d of %d"},
    {"хозяин", "the host"},
    {"вы", "you"},
    {"пинг %d мс", "ping %d ms"},
    {"Начинайте, когда хотите: друзья придут на ваш уровень сами, и те, кто войдёт позже.", "Begin when you like: your friends will appear in your level by themselves, even if they join later."},
    {"Выберите героя. Через несколько секунд после начала вы окажетесь рядом с хозяином. Ваша прежняя история сохранится.",
     "Choose your hero. A few seconds after the game begins you will be next to the host. Your own story stays saved."},
    {"Новый герой", "New hero"},
    {"Продолжить", "Continue"},
    {"Закончить", "End game"},
    {"Выйти", "Leave"},
    {"Связь с хозяином пропала, пробую снова.", "The host cannot be reached, trying again."},
    {"Игрок", "Player"},
    {"Порт %d занят другой программой или другой игрой. Возьмите другой.", "Port %d is already used by another program or game. Choose another one."},
    {"По адресу %s никто не отвечает.\n\nПроверьте адрес. Хозяин должен открыть игру в этом же меню. Если вы играете через интернет, у него должен быть открыт порт %d (TCP и UDP).",
     "Nobody answers at %s.\n\nCheck the address. The host must have opened a game in this same menu. Over the internet, port %d (TCP and UDP) must be open on their side."},
    {"В игре нет свободных мест.", "The game is full."},
    {"У хозяина другая версия Exanima Creation Kit. Поставьте одинаковую.", "The host has a different version of Exanima Creation Kit. Install the same one."},
    {"Адрес пишется так: 192.168.0.5 или 192.168.0.5:27960", "An address looks like this: 192.168.0.5 or 192.168.0.5:27960"},
    {"Порт — число от 1 до 65535.", "A port is a number from 1 to 65535."},
    {"Хозяин закончил игру, или связь с ним пропала.", "The host has ended the game or can no longer be reached."},
    {"Вас не пустили", "You were not let in"},
    {"Сеть не запустилась: подробности в Userdata\\eck_runtime.log.", "The network did not start: see Userdata\\eck_runtime.log."},
    {"Модов в этой копии игры пока нет. Положите файлы .eckmod в папку модов: они появятся здесь.", "This copy of the game has no mods yet. Put .eckmod files into the mods folder and they will show up here."},
    {"Щёлкните мод, чтобы включить или выключить его.", "Click a mod to switch it on or off."},
    {"Игра закроется, соберётся заново и откроется сама%s. Сохранения останутся.", "The game will close, rebuild and reopen by itself%s. Your saves stay."},
    {", около %d с", ", in about %d s"},
    {"Применить", "Apply"},
    {"Папка модов", "Mods folder"},
    {"включён", "on"},
    {"выключен", "off"},
    {"включится", "will be on"},
    {"выключится", "will be off"},
    {"ваш проект", "your project"},
    {"автор %s", "by %s"},
    {"Читаю новые файлы модов.", "Reading new files of mods."},
    {"Проверяю, подходят ли моды друг к другу.", "Checking that the mods work together."},
    {"Программы, которая собирает игру, рядом нет. Поставьте моды заново установщиком модов.", "The program that builds the game is missing. Install the mods again with the mod installer."},
    {"Список модов не записался.", "The list of mods could not be saved."},
    {"Раньше", "Previous"},
    {"Дальше", "Next"},
    {"\n\nПродолжить?", "\n\nContinue?"},
    {"\nОткрыть меню «Моды»?", "\nOpen the Mods menu?"},
    {"Да", "Yes"},
    {"Нет", "No"},
    {"ОК", "OK"},
    {"Это пробная копия редактора: в ней всегда ваш проект. Моды переключают в копии, которую собрал установщик модов.",
     "This is the editor's test copy: your project is always in it. Mods are switched in a copy made by the mod installer."},
    {"Сейчас открыта сетевая игра. Сначала выйдите из неё.", "A multiplayer game is open now. Leave it first."},
};
static char *g_words[WORDS][2];

static const char *W(int i)
{
    const char *s = g_words[i][WordsRussian() ? 0 : 1];
    return s ? s : "";
}

/* ------------------------------------------------------------------ what was typed last */

#define MOST_LAST 5
#define MOST_NEAR 8
#define WHERE 72
static wchar_t g_kept_at[MAX_PATH];
static struct { char name[25]; int port; char last[MOST_LAST][WHERE]; } g_kept;

static void KeptRead(void)
{
    char line[256];
    FILE *f;
    int n = 0;
    if (_wfopen_s(&f, g_kept_at, L"rb") || !f)
        return;
    if (fgets(line, sizeof line, f) && !strncmp(line, "eck-together 1", 14))
        while (fgets(line, sizeof line, f))
        {
            line[strcspn(line, "\r\n")] = 0;
            if (!strncmp(line, "name ", 5))
                strncpy_s(g_kept.name, sizeof g_kept.name, line + 5, _TRUNCATE);
            else if (!strncmp(line, "last ", 5) && line[5] && n < MOST_LAST)
                strncpy_s(g_kept.last[n++], WHERE, line + 5, _TRUNCATE);
            else if (!strncmp(line, "port ", 5))
                g_kept.port = atoi(line + 5);
        }
    fclose(f);
    if (g_kept.port < 1 || g_kept.port > 65535)
        g_kept.port = 0;
}

static void KeptWrite(void)
{
    FILE *f;
    int i;
    if (_wfopen_s(&f, g_kept_at, L"wb") || !f)
        return;
    fprintf(f, "eck-together 1\nname %s\nport %d\n", g_kept.name, g_kept.port);
    for (i = 0; i < MOST_LAST; i++)
        if (g_kept.last[i][0])
            fprintf(f, "last %s\n", g_kept.last[i]);
    fclose(f);
}

/* the one he goes to now comes first */
static void KeepLast(const char *where)
{
    char at[WHERE];
    int i;
    strncpy_s(at, sizeof at, where, _TRUNCATE);
    for (i = 0; i < MOST_LAST - 1 && _stricmp(g_kept.last[i], at); i++)
        ;
    memmove(g_kept.last[1], g_kept.last[0], (size_t)i * WHERE);
    strcpy_s(g_kept.last[0], WHERE, at);
    KeptWrite();
}

/* ------------------------------------------------------------------ the windows */

enum { NONE, FIND, GATHER, MODS };          /* a game is opened or found; those who are in; the mods */
#define WIDE 600
#define LEFT 12
#define TILE 30
#define TILES 5
#define MOD_TILE 44
#define MODS_SHOWN 7

enum { ASK_NOTHING, ASK_APPLY, ASK_MODS };
static struct
{
    BYTE *form, *box, *menu;
    int page, from_level;               /* what it shows; it was opened out of a story that is played */
    int bottom, across;                 /* where its last button stands, as it was asked for: by it the others are found on the screen */
    int first;                          /* of the mods: the first that is shown */
    int asks;                           /* what the question over it is about: ASK_… */
    int story;                          /* a story is begun (1) or gone on with (2) when it has closed */
    int next;                           /* the window that opens when it has closed */
    int seen;                           /* what was seen last: when it is another, the window is painted anew */
    int was_in;
    int pictures;                       /* drawn with it, up to two */
    DWORD shown;                        /* the moment of the last of these */
} g_win;

/* Whoever presses a word of the first menu twice has his second press in the window that has come up under the mouse meanwhile. SEEN: «Network game» pressed twice, and he was on his way into the game he had been in last,
   for its line stands where the word had stood */
#define TWICE 700
static int JustShown(void) { return g_win.pictures < 2 || GetTickCount() - g_win.shown < TWICE; }
static struct { int on, asks; const char *title; char text[1500]; } g_after;      /* what is said over the window that opens next */
static BYTE g_class[0x200];
static BYTE g_rows[24][ROW];
static NearGame g_near[MOST_NEAR];
static char g_to[WHERE];                /* where he goes */
static int g_watched;                   /* 1 — what happens is looked at in every frame; 2 — and the helper reads new files of mods */
static int g_checks;                    /* the helper looks whether the mods go together */

enum { F_NAME, F_PORT, F_OPEN, F_WHERE, F_JOIN, F_TILES, F_BACK = F_TILES + TILES, F_ROWS };
enum { G_NEW, G_ON_WITH, G_END, G_ROWS };
enum { L_LEAVE, L_BACK, L_ROWS };
enum { M_APPLY, M_FOLDER, M_BEFORE, M_NEXT, M_TILES };

static void Open(BYTE *menu, int page);
static char Watch(void *data);
static void OnAnswered(BYTE *box);
static void OnAnswer(BYTE *row);

static float Px(float v) { return v * I32AT(GAME(UNIT), 0) / 4; }

/* a word or a question over the window. (The game has a box of its own for that, but it knows one line only) */
#define BOX_WIDE 460
#define BOX_LINES 14
static struct { int bottom, across, count, yes; char lines[BOX_LINES][160]; } g_box;
static BYTE g_box_rows[2][ROW];

/* (the title is one of the words above: the window keeps it) */
static void Boxed(const char *title, const char *text, int asks)
{
    BYTE *font = PTRAT(GAME(FONT), 0);
    int high, middle = BOX_WIDE / 2;
    if (g_win.box || !font)
        return;
    if (g_win.next)
    {
        g_after.on = 1;
        g_after.asks = asks;
        g_after.title = title;
        strncpy_s(g_after.text, sizeof g_after.text, text, _TRUNCATE);
        return;
    }
    memset(&g_box, 0, sizeof g_box);
    g_box.count = TextWrap(font, text, (int)Px(BOX_WIDE - 2 * LEFT), g_box.lines, BOX_LINES);
    high = 16 + g_box.count * 18 + 16 + 24;
    high += -high & 3;
    g_box.bottom = high - 24;
    g_box.across = asks ? middle + 6 : middle - 50;
    if (asks)
        FormPut(g_box_rows, 0, ROW_BUTTON, middle - 106, g_box.bottom, 100, 24, W(W_YES), FRAMED, (void *)OnAnswer);
    FormPut(g_box_rows, asks != 0, ROW_BUTTON, g_box.across, g_box.bottom, 100, 24, W(asks ? W_NO : W_OK), FRAMED, (void *)OnAnswer);
    g_win.asks = asks;
    g_win.box = FormMake(g_class, title, BOX_WIDE + 12, high + 36, g_box_rows, asks ? 2 : 1, OnAnswered);
    if (!g_win.box)
        return;
    FormShow(g_win.box, 0);
    FormFront(g_win.box);
    FormAnew();
}

static void Says(const char *title, const char *format, ...)
{
    char text[1500];
    va_list args;
    va_start(args, format);
    _vsnprintf_s(text, sizeof text, _TRUNCATE, format, args);
    va_end(args);
    Boxed(title, text, ASK_NOTHING);
}

int MenuShown(void) { return g_win.form != NULL || g_win.box != NULL || g_win.next || g_win.story; }

int MenuEscape(void)
{
    BYTE *top = g_win.box ? g_win.box : g_win.form;
    if (!top)
        return 0;
    FormClose(top);
    return 1;
}

static void Off(int row, int off)
{
    BYTE *r = g_win.form ? FormRow(g_win.form, row) : NULL;
    if (r)
        U32AT(r, 0x1C) = (U32AT(r, 0x1C) & ~(DWORD)ROW_OFF) | (off ? ROW_OFF : 0);
}

static int RowNumber(const BYTE *row) { return g_win.form ? (int)((row - PTRAT(g_win.form, 0x98)) / ROW) : -1; }

/* what stands in a line of typing, without the blanks around it */
static void Typed(int row, char *out, int size)
{
    BYTE *r = g_win.form ? FormRow(g_win.form, row) : NULL;
    const char *s = r ? (const char *)PTRAT(r, 0x10) : NULL;
    int n;
    out[0] = 0;
    if (!s)
        return;
    while (*s == ' ')
        s++;
    strncpy_s(out, size, s, _TRUNCATE);
    for (n = (int)strlen(out); n && out[n - 1] == ' '; n--)
        out[n - 1] = 0;
}

/* ------------------------------------------------------------------ painting */

typedef struct { BYTE *font; float x, y; Rgba usual, bright, dim, soft; float clear; } Pen;     /* soft — of what is only told beside the rest */

static int PenOf(BYTE *form, Pen *p, int across, int bottom, int under)
{
    BYTE *theme = PTRAT(GAME(THEME), 0), *last = FormRow(form, I32AT(form, 0x90));
    p->font = PTRAT(GAME(FONT), 0);
    if (!theme || !p->font || !last)
        return 0;
    memcpy(&p->usual, theme + 0xE4, 4);
    memcpy(&p->bright, theme + 0xE8, 4);
    memcpy(&p->dim, theme + 0xD4, 4);
    p->clear = 1;
    if (under)
    {
        /* (a question lies over the window, and one can look through it) */
        p->usual.a /= 4, p->bright.a /= 4, p->dim.a /= 4;
        p->clear = 0.3f;
    }
    p->soft = p->usual;
    p->soft.r = (BYTE)((p->usual.r * 3 + p->dim.r) / 4);
    p->soft.g = (BYTE)((p->usual.g * 3 + p->dim.g) / 4);
    p->soft.b = (BYTE)((p->usual.b * 3 + p->dim.b) / 4);
    /* the last button stands where it was asked for: so everything else is found */
    p->x = I16AT(last, 4) - Px((float)across);
    p->y = I16AT(last, 6) - Px((float)bottom);
    return 1;
}

/* a line of letters: where its upper left corner is, by the measure the window was drawn up in */
static void Put(const Pen *p, float x, float y, int wide, Rgba c, const char *format, ...)
{
    Line l;
    char text[256];
    va_list args;
    va_start(args, format);
    _vsnprintf_s(text, sizeof text, _TRUNCATE, format, args);
    va_end(args);
    LineSay(&l, "%s", text);
    if (wide)
        LineFit(p->font, &l, (int)Px((float)wide));
    Inks(2, p->font);
    LineWrite(p->x + Px(x), p->y + Px(y) + I32AT(p->font, 0xC), &l, c);
}

static int PutText(const Pen *p, float x, float y, int wide, int most, Rgba c, const char *text)
{
    static char lines[12][160];
    int n = TextWrap(p->font, text, (int)Px((float)wide), lines, min(most, 12)), i;
    for (i = 0; i < n; i++)
        Put(p, x, y + i * 18, 0, c, "%s", lines[i]);
    return n;
}

static void Shade(const Pen *p, float x, float y, float w, float h, Rgba c)
{
    c.a = (BYTE)(c.a * p->clear);
    Inks(1, NULL);
    FormBox(p->x + Px(x), p->y + Px(y), p->x + Px(x + w), p->y + Px(y + h), c);
}

static void Rule(const Pen *p, float y)
{
    Rgba c = p->dim;
    c.a = (BYTE)(c.a / 3);
    Inks(1, NULL);
    FormBox(p->x + Px(LEFT), p->y + Px(y), p->x + Px(WIDE - LEFT), p->y + Px(y) + 1, c);
}

static const Rgba TileShade = {0, 0, 0, 100}, TileGlow = {255, 204, 140, 24};

/* what stands in the tiles of the first window: the games that are seen, then the addresses of before */
static int Offers(int tile, NearGame **game, const char **where)
{
    int i, n = 0;
    *game = NULL;
    *where = NULL;
    for (i = 0; i < MOST_NEAR; i++)
        if (g_near[i].seen && n++ == tile)
        {
            *game = &g_near[i];
            return 1;
        }
    for (i = 0; i < MOST_LAST; i++)
        if (g_kept.last[i][0] && n++ == tile)
        {
            *where = g_kept.last[i];
            return 1;
        }
    return 0;
}

static void PaintFind(BYTE *form, const Pen *p)
{
    int i;
    Put(p, LEFT, 16, 0, p->usual, "%s", W(W_NAME));
    Rule(p, 48);
    Put(p, LEFT, 56, 0, p->bright, "%s", W(W_OPEN_HEAD));
    Put(p, LEFT, 78, WIDE - 2 * LEFT, p->soft, "%s", W(W_OPEN_TEXT));
    Put(p, LEFT, 104, 0, p->usual, "%s", W(W_PORT));
    Rule(p, 136);
    Put(p, LEFT, 144, 0, p->bright, "%s", W(W_JOIN_HEAD));
    Put(p, LEFT, 172, 0, p->usual, "%s", W(W_ADDRESS));
    Put(p, LEFT, 206, 0, p->soft, "%s", W(W_NEAR));
    for (i = 0; i < TILES; i++)
    {
        BYTE *row = FormRow(form, F_TILES + i);
        float y = 228 + (float)i * (TILE + 4);
        NearGame *g;
        const char *where;
        if (!row || !Offers(i, &g, &where))
        {
            if (!i)
                Put(p, LEFT + 10, y + 7, 0, p->soft, "%s", W(W_NEAR_NONE));
            break;
        }
        Shade(p, LEFT + 1, y + 1, WIDE - 2 * LEFT - 2, TILE - 2, ROW_UNDER(row) && !g_win.box ? TileGlow : TileShade);
        if (g)
        {
            char at[WHERE], count[32];
            _snprintf_s(at, sizeof at, _TRUNCATE, "%s:%d", g->at, g->port);
            _snprintf_s(count, sizeof count, _TRUNCATE, W(W_OF), g->players, g->most);
            Put(p, LEFT + 10, y + 7, 200, p->bright, "%s", g->name);
            Put(p, LEFT + 220, y + 7, 160, p->usual, "%s", at);
            Put(p, LEFT + 384, y + 7, 70, p->usual, "%s", count);
            Put(p, LEFT + 460, y + 7, 110, g->same ? p->usual : p->dim, "%s", W(g->same ? W_SAME : W_OTHER));
        }
        else
        {
            Put(p, LEFT + 10, y + 7, 440, p->usual, "%s", where);
            Put(p, LEFT + 460, y + 7, 110, p->soft, "%s", W(W_RECENT));
        }
    }
}

static void PaintGather(const Pen *p)
{
    int i, n = 0, port = 0, most = 0, state = WireState(NULL), host = NetHosts();
    char text[400];
    float y = 16;
    NetOffered(&port, &most);
    if (host)
    {
        static char list[4][24];
        static int count = -1;
        static ULONGLONG asked;
        /* (another network card may have come: a VPN) */
        if (count < 0 || GetTickCount64() - asked > 15000)
        {
            asked = GetTickCount64();
            if (NetAt()[0])
                strcpy_s(list[0], sizeof list[0], NetAt());
            count = NetAt()[0] ? 1 : WireAddresses(list, 4);
        }
        Put(p, LEFT, y, 0, p->usual, "%s", W(W_HOSTED));
        for (i = 0, y += 22; i < count; i++)
            Put(p, LEFT + 20 + (float)(i % 2) * 280, y + (float)(i / 2) * 20, 270, p->bright, "%s:%d", list[i], g_kept.port);
        y += (float)((max(count, 1) + 1) / 2 * 20 + 6);
        _snprintf_s(text, sizeof text, _TRUNCATE, W(W_FAR), g_kept.port);
        y += (float)PutText(p, LEFT, y, WIDE - 2 * LEFT, 3, p->soft, text) * 18 + 6;
    }
    else if (state == WIRE_IN)
    {
        Put(p, LEFT, y, WIDE - 2 * LEFT, p->bright, W(W_JOINED), WireName(0));
        y += 30;
    }
    else
    {
        int tries = 0;
        WireState(&tries);
        Put(p, LEFT, y, WIDE - 2 * LEFT, p->bright, W(W_GOING), g_to);
        if (g_win.was_in || tries > 0)
            Put(p, LEFT, y + 22, WIDE - 2 * LEFT, p->soft, "%s", W(g_win.was_in ? W_LOST : W_TRY));
        return;
    }
    Rule(p, y);
    for (i = 0; i < MAX_PLAYERS; i++)
        n += WireHere(i);
    if (host)
        Put(p, LEFT, y + 10, 0, p->usual, W(W_PLAYERS), n, most);
    for (i = n = 0; i < MAX_PLAYERS; i++)
        if (WireHere(i))
        {
            Put(p, LEFT + 20, y + 32 + (float)n * 20, 300, p->bright, "%s", WireName(i));
            text[0] = 0;
            if (!i)
                strcat_s(text, sizeof text, W(W_THE_HOST));
            if (!i && i == WireMe())
                strcat_s(text, sizeof text, ", ");
            if (i == WireMe())
                strcat_s(text, sizeof text, W(W_YOU));
            /* (a guest is tied to the host alone: the way to the other guests goes through him) */
            if (i != WireMe() && (host || !i) && WireTrip(i) > 0)
            {
                if (text[0])
                    strcat_s(text, sizeof text, ", ");
                _snprintf_s(text + strlen(text), sizeof text - strlen(text), _TRUNCATE, W(W_TRIP), WireTrip(i));
            }
            Put(p, LEFT + 330, y + 32 + (float)n * 20, 200, p->soft, "%s", text);
            n++;
        }
    if (!g_win.from_level)
        PutText(p, LEFT, (float)g_win.bottom - 50, WIDE - 2 * LEFT, 2, p->usual, W(host ? W_HOST_NEXT : W_GUEST_NEXT));
}

static void Square(float x, float y, float side, float thick, Rgba c)
{
    FormBox(x, y, x + side, y + thick, c);
    FormBox(x, y + side - thick, x + side, y + side, c);
    FormBox(x, y + thick, x + thick, y + side - thick, c);
    FormBox(x + side - thick, y + thick, x + side, y + side - thick, c);
}

static void ToBuild(char *text, int size)
{
    char about[64];
    about[0] = 0;
    if (ModsSeconds())
        _snprintf_s(about, sizeof about, _TRUNCATE, W(W_SECONDS), ModsSeconds());
    _snprintf_s(text, size, _TRUNCATE, W(W_ANEW), about);
}

static void PaintMods(BYTE *form, const Pen *p)
{
    int i, russian = WordsRussian(), n = min(MODS_SHOWN, ModsCount() - g_win.first), tiles = min(MODS_SHOWN, max(ModsCount(), 1));
    float y;
    if (!ModsCount())
        PutText(p, LEFT, 16, WIDE - 2 * LEFT, 2, p->usual, W(ModsTrial() ? W_TRIAL : W_NO_MODS));
    for (i = 0; i < n; i++)
    {
        const Mod *m = ModAt(g_win.first + i);
        BYTE *row = FormRow(form, M_TILES + i);
        float x0, y0, side = floorf(Px(14)), thick = max(1.0f, floorf(Px(1)));
        char by[160];
        if (!row)
            break;
        y = 12 + (float)i * (MOD_TILE + 4);
        Shade(p, LEFT + 1, y + 1, WIDE - 2 * LEFT - 2, MOD_TILE - 2, ROW_UNDER(row) && !g_win.box && m->way != MOD_OWN ? TileGlow : TileShade);
        /* the box, and in it the mark of one that is wanted */
        x0 = floorf(p->x + Px(LEFT + 14));
        y0 = floorf(p->y + Px(y + (MOD_TILE - 14) / 2.0f));
        Inks(1, NULL);
        Square(x0, y0, side, thick, p->usual);
        if (m->on)
            FormBox(x0 + 3 * thick, y0 + 3 * thick, x0 + side - 3 * thick, y0 + side - 3 * thick, p->bright);
        Put(p, LEFT + 44, y + 5, 350, m->on ? p->bright : p->usual, "%s", m->title[!russian]);
        by[0] = 0;
        if (m->author[0])
            _snprintf_s(by, sizeof by, _TRUNCATE, W(W_BY), m->author);
        Put(p, LEFT + 44, y + 23, 350, p->soft, "%s%s%s", m->version, m->version[0] && by[0] ? ", " : "", by);
        Put(p, LEFT + 414, y + 14, 150, m->on != m->in ? p->bright : p->soft, "%s", W(m->way == MOD_OWN ? W_OWN : m->on != m->in ? (m->on ? W_WILL_ON : W_WILL_OFF) : m->on ? W_IS_ON : W_IS_OFF));
    }
    y = 12 + (float)tiles * (MOD_TILE + 4) + 4;
    if (ModsTrial())
    {
        if (ModsCount())
            PutText(p, LEFT, y, WIDE - 2 * LEFT, 2, p->soft, W(W_TRIAL));
    }
    else if (g_checks)
        Put(p, LEFT, y, WIDE - 2 * LEFT, p->bright, "%s", W(W_CHECKING));
    else if (ModsWaiting())
    {
        char text[256];
        ToBuild(text, sizeof text);
        PutText(p, LEFT, y, WIDE - 2 * LEFT, 2, p->bright, text);
    }
    else if (g_watched == 2)
        Put(p, LEFT, y, WIDE - 2 * LEFT, p->soft, "%s", W(W_READING));
    else if (ModsCount())
        Put(p, LEFT, y, WIDE - 2 * LEFT, p->soft, "%s", W(W_CLICK));
}

static void OnPaint(BYTE *form)
{
    Pen p;
    int i;
    FormPaint(form);
    if (form != g_win.form && form != g_win.box)
        return;
    __try
    {
        if (form == g_win.box)
        {
            static const Rgba dark = {0, 0, 0, 170};
            if (PenOf(form, &p, g_box.across, g_box.bottom, 0))
            {
                Shade(&p, 4, 4, BOX_WIDE - 8, (float)g_box.bottom - 10, dark);
                for (i = 0; i < g_box.count; i++)
                    Put(&p, LEFT, 14 + (float)i * 18, 0, p.bright, "%s", g_box.lines[i]);
            }
            return;
        }
        if (!PenOf(form, &p, g_win.across, g_win.bottom, g_win.box != NULL))
            return;
        if (g_win.page == FIND)
            PaintFind(form, &p);
        else if (g_win.page == GATHER)
            PaintGather(&p);
        else if (g_win.page == MODS)
            PaintMods(form, &p);
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("menu fault painting");
    }
}

/* ------------------------------------------------------------------ what the buttons do */

static void Mainly(JobFn fn, void *data) { ((QueueFn)GAME(0x1A890))(GAME(MAIN_QUEUE), fn, data); }

/* the window goes, another comes in its place */
static void Turn(int page)
{
    g_win.next = page;
    FormClose(g_win.form);
}

static void OnBack(BYTE *row)
{
    if (!g_win.box)
        FormClose(PTRAT(row, 0x20));
}

static void TakeName(void)
{
    char name[sizeof g_kept.name];
    Typed(F_NAME, name, sizeof name);
    strcpy_s(g_kept.name, sizeof g_kept.name, name);
}

static const char *Name(void) { return g_kept.name[0] ? g_kept.name : W(W_NO_PLAYER); }

static void OnOpen(BYTE *row)
{
    char text[16];
    int port;
    (void)row;
    if (g_win.box || g_win.page != FIND)
        return;
    TakeName();
    Typed(F_PORT, text, sizeof text);
    port = atoi(text);
    if (port < 1 || port > 65535)
    {
        Says(W(W_NET_TITLE), "%s", W(W_BAD_PORT));
        return;
    }
    g_kept.port = port;
    KeptWrite();
    if (!NetHost(Name(), port))
    {
        if (NetBroken())
            Says(W(W_NET_TITLE), "%s", W(W_NO_NET));
        else
            Says(W(W_NET_TITLE), W(W_TAKEN), port);
        return;
    }
    Turn(GATHER);
}

/* «192.168.1.5», «192.168.1.5:28000», «friend.example.org»: the name and the port; 0 — it is no address */
static int Address(const char *text, char *host, int size, int *port)
{
    const char *colon = strrchr(text, ':'), *s;
    int n = colon ? (int)(colon - text) : (int)strlen(text), dots = 0, digits = 1;
    if (colon)
    {
        *port = 0;
        for (s = colon + 1; *s >= '0' && *s <= '9' && *port < 100000; s++)
            *port = *port * 10 + *s - '0';
        if (*s || *port < 1 || *port > 65535)
            return 0;
    }
    if (n < 1 || n >= size || text[0] == '.' || text[0] == '-' || text[n - 1] == '.' || text[n - 1] == '-')
        return 0;
    strncpy_s(host, size, text, n);
    for (s = host; *s; s++)
    {
        int letter = (*s >= 'a' && *s <= 'z') || (*s >= 'A' && *s <= 'Z') || *s == '-', digit = *s >= '0' && *s <= '9';
        if (!letter && !digit && *s != '.')
            return 0;
        dots += *s == '.';
        digits &= !letter;
    }
    if (digits)
    {
        /* («300.1.2.3» is a mistake of a hand, not a name) */
        int a = 0, b = 0, c = 0, d = 0, end = 0;
        return dots == 3 && sscanf_s(host, "%d.%d.%d.%d%n", &a, &b, &c, &d, &end) == 4 && !host[end] && a < 256 && b < 256 && c < 256 && d < 256;
    }
    return 1;
}

static void Join(const char *where)
{
    char host[WHERE];
    int port = 27960, usual;
    NetOffered(&port, NULL);
    usual = port;
    TakeName();
    if (!Address(where, host, sizeof host, &port))
    {
        Says(W(W_NET_TITLE), "%s", W(W_BAD_ADDRESS));
        return;
    }
    /* (the usual port is not told: one address stays one address) */
    _snprintf_s(g_to, sizeof g_to, _TRUNCATE, port == usual ? "%s" : "%s:%d", host, port);
    KeepLast(g_to);
    if (!NetJoin(Name(), host, port))
    {
        Says(W(W_NET_TITLE), "%s", W(W_NO_NET));
        return;
    }
    Turn(GATHER);
}

static void OnJoin(BYTE *row)
{
    char where[WHERE];
    (void)row;
    if (g_win.box || g_win.page != FIND)
        return;
    Typed(F_WHERE, where, sizeof where);
    Join(where);
}

static char Offered(void *data)
{
    NearGame *g;
    const char *where;
    char at[WHERE];
    if (g_win.box || !g_win.form || g_win.page != FIND || !Offers((int)(LONG_PTR)data, &g, &where))
        return 0;
    if (g)
        _snprintf_s(at, sizeof at, _TRUNCATE, "%s:%d", g->at, g->port);
    else
        strcpy_s(at, sizeof at, where);
    Join(at);
    return 0;
}

/* (a word is chosen when the button of the mouse goes down, and the window under it comes to the front after that: what is done, a moment later) */
static void OnTile(BYTE *row)
{
    int i = RowNumber(row) - F_TILES;
    if (!g_win.box && g_win.page == FIND && i >= 0 && i < TILES && !JustShown())
        Mainly(Offered, (void *)(LONG_PTR)i);
}

static void OnStory(BYTE *row)
{
    if (g_win.box || g_win.page != GATHER || (!NetHosts() && WireState(NULL) != WIRE_IN))
        return;
    g_win.story = RowNumber(row) == G_NEW ? 1 : 2;
    FormClose(g_win.form);
}

static void OnLeave(BYTE *row)
{
    if (g_win.box)
        return;
    NetEnd();
    FormClose(PTRAT(row, 0x20));
}

static void Tiles(void)
{
    int i, n = ModsCount();
    for (i = 0; i < MODS_SHOWN && i < max(n, 1); i++)
    {
        const Mod *m = ModAt(g_win.first + i);
        Off(M_TILES + i, !m || m->way == MOD_OWN);
    }
    Off(M_APPLY, !ModsWaiting() || g_checks);
    Off(M_BEFORE, g_win.first < 1);
    Off(M_NEXT, g_win.first + MODS_SHOWN >= n);
    FormAnew();
}

static void OnMod(BYTE *row)
{
    int i = RowNumber(row) - M_TILES;
    if (g_win.box || g_checks || g_win.page != MODS || i < 0 || i >= MODS_SHOWN || !ModAt(g_win.first + i) || JustShown())
        return;
    if (NetOn() && !strcmp(ModAt(g_win.first + i)->feature, "network"))
        Says(W(W_MODS_TITLE), "%s", W(W_PLAYING));
    else if (!ModsSwitch(g_win.first + i))
        Says(W(W_MODS_TITLE), "%s", W(W_NOT_WRITTEN));
    Tiles();
}

/* «Сетевая игра», «Сохранение и загрузка» have been switched: the first menu below this window has other items when it is seen again */
static int g_other_items;
static void OnOffers(int on) { (void)on; g_other_items = 1; }

static void OnSide(BYTE *row)
{
    if (g_win.box)
        return;
    g_win.first = max(0, g_win.first + (RowNumber(row) == M_NEXT ? MODS_SHOWN : -MODS_SHOWN));
    Tiles();
}

static void OnFolder(BYTE *row)
{
    (void)row;
    if (!g_win.box && !ModsTrial())
        ModsFolder();
}

static void OnApply(BYTE *row)
{
    char text[600];
    (void)row;
    if (g_win.box || g_checks || !ModsWaiting())
        return;
    ToBuild(text, sizeof text);
    strcat_s(text, sizeof text, W(W_GO_ON));
    Boxed(W(W_MODS_TITLE), text, ASK_APPLY);
}

static void OnAnswer(BYTE *row)
{
    BYTE *box = PTRAT(row, 0x20);
    if (box != g_win.box)
        return;
    g_box.yes = g_win.asks && row == FormRow(box, 0);
    FormClose(box);
}

static void OnAnswered(BYTE *box)
{
    int yes = g_box.yes, asks = g_win.asks;
    if (box != g_win.box)
        return;
    g_win.box = NULL;
    FormAnew();
    g_win.asks = ASK_NOTHING;
    if (yes && asks == ASK_APPLY)
    {
        /* first whether they go together at all: the game is not closed for nothing */
        g_checks = ModsApply(WordsRussian());
        if (!g_checks)
            Says(W(W_MODS_TITLE), "%s", W(W_NO_HELPER));
        if (g_win.form && g_win.page == MODS)
            Tiles();
    }
    else if (yes && asks == ASK_MODS && g_win.form)
        Turn(MODS);
}

/* ------------------------------------------------------------------ opening, closing */

/* the menu is there again: now the story begins */
static char Begins(void *data)
{
    BYTE *menu = g_win.menu;
    int story = g_win.story;
    (void)data;
    g_win.story = 0;
    if (story && menu && MenuAble(menu, story))
        MenuChoose(menu, story);
    else
        NetEnd();
    return 0;
}

static char Another(void *data)
{
    int page = g_win.next;
    (void)data;
    g_win.next = NONE;
    if (page && !g_win.form)
        Open(g_win.menu, page);
    if (g_after.on)
    {
        g_after.on = 0;
        Boxed(g_after.title, g_after.text, g_after.asks);
    }
    return 0;
}

static void OnClosed(BYTE *form)
{
    int page = g_win.page;
    if (form != g_win.form)
        return;
    if (page == FIND)
    {
        TakeName();
        KeptWrite();
        WireSeekEnd();
    }
    if (page == MODS && g_checks)
    {
        g_checks = 0;
        ModsCancel();
    }
    g_win.form = NULL;
    g_win.page = NONE;
    /* (by its own cross, from under a question: that goes too) */
    if (g_win.box && !g_win.next)
        FormClose(g_win.box);
    if (g_win.next)
    {
        Mainly(Another, NULL);
        return;
    }
    if (g_win.story)
        Mainly(Begins, NULL);
    else if (page == GATHER && !g_win.from_level)
        NetEnd();
    if (g_other_items)
        MenuFirst(g_win.menu);
    g_other_items = 0;
    MenuFree(g_win.menu);
}

static char *Own(const char *text) { return text[0] ? GameString(text, (int)strlen(text)) : NULL; }

static void Open(BYTE *menu, int page)
{
    BYTE *form;
    int count, high, i, first, right = WIDE - LEFT;
    if (g_win.form)
        return;
    memset(g_rows, 0, sizeof g_rows);
    g_win.menu = menu;
    g_win.page = page;
    g_win.from_level = U32AT(GAME(STATE), 0) == 3;
    g_win.first = g_win.was_in = g_win.seen = 0;
    if (page == FIND)
    {
        char port[16];
        if (!g_kept.port)
            NetOffered(&g_kept.port, NULL);
        sprintf_s(port, sizeof port, "%d", g_kept.port);
        high = 228 + TILES * (TILE + 4) + 8 + 24;
        FormPut(g_rows, F_NAME, ROW_TYPING, 150, 12, 250, 24, Own(Name()), TYPED, NULL);
        U32AT(g_rows[F_NAME], 0x58) = sizeof g_kept.name - 1;
        FormPut(g_rows, F_PORT, ROW_TYPING, 150, 100, 80, 24, Own(port), TYPED | DIGITS, NULL);
        U32AT(g_rows[F_PORT], 0x58) = 5;
        FormPut(g_rows, F_OPEN, ROW_BUTTON, right - 150, 100, 150, 24, W(W_OPEN), FRAMED, (void *)OnOpen);
        FormPut(g_rows, F_WHERE, ROW_TYPING, 150, 168, 250, 24, Own(g_kept.last[0]), TYPED, (void *)OnJoin);
        U32AT(g_rows[F_WHERE], 0x58) = WHERE - 1;
        FormPut(g_rows, F_JOIN, ROW_BUTTON, right - 150, 168, 150, 24, W(W_JOIN), FRAMED, (void *)OnJoin);
        for (i = 0; i < TILES; i++)
            FormPut(g_rows, F_TILES + i, ROW_WORD, LEFT, 228 + i * (TILE + 4), WIDE - 2 * LEFT, TILE, NULL, 0, (void *)OnTile);
        count = F_ROWS;
        first = F_OPEN;
        memset(g_near, 0, sizeof g_near);
    }
    else if (page == GATHER && g_win.from_level)
    {
        high = 280;
        FormPut(g_rows, L_LEAVE, ROW_BUTTON, LEFT, high - 24, 150, 24, W(NetHosts() ? W_STOP : W_LEAVE), FRAMED, (void *)OnLeave);
        count = L_ROWS;
        first = L_BACK;
    }
    else if (page == GATHER)
    {
        high = 320;
        FormPut(g_rows, G_NEW, ROW_BUTTON, LEFT, high - 24, 170, 24, W(W_NEW), FRAMED, (void *)OnStory);
        FormPut(g_rows, G_ON_WITH, ROW_BUTTON, LEFT + 178, high - 24, 170, 24, W(W_ON_WITH), FRAMED, (void *)OnStory);
        count = G_ROWS;
        first = NetHosts() ? G_NEW : G_END;
    }
    else
    {
        int tiles = min(MODS_SHOWN, max(ModsCount(), 1)), trial = ModsTrial();
        high = 12 + tiles * (MOD_TILE + 4) + 44 + 8 + 24;
        FormPut(g_rows, M_APPLY, trial ? ROW_WORD : ROW_BUTTON, LEFT, high - 24, 130, 24, trial ? NULL : W(W_APPLY), trial ? 0 : FRAMED, (void *)OnApply);
        FormPut(g_rows, M_FOLDER, trial ? ROW_WORD : ROW_BUTTON, LEFT + 138, high - 24, 130, 24, trial ? NULL : W(W_FOLDER), trial ? 0 : FRAMED, (void *)OnFolder);
        /* (all of them stand in the window as a rule) */
        FormPut(g_rows, M_BEFORE, ModsCount() > MODS_SHOWN ? ROW_BUTTON : ROW_WORD, LEFT + 276, high - 24, 84, 24, ModsCount() > MODS_SHOWN ? W(W_BEFORE) : NULL, ModsCount() > MODS_SHOWN ? FRAMED : 0, (void *)OnSide);
        FormPut(g_rows, M_NEXT, ModsCount() > MODS_SHOWN ? ROW_BUTTON : ROW_WORD, LEFT + 364, high - 24, 84, 24, ModsCount() > MODS_SHOWN ? W(W_NEXT) : NULL, ModsCount() > MODS_SHOWN ? FRAMED : 0, (void *)OnSide);
        for (i = 0; i < tiles; i++)
            FormPut(g_rows, M_TILES + i, ModsCount() ? ROW_BUTTON : ROW_WORD, LEFT, 12 + i * (MOD_TILE + 4), WIDE - 2 * LEFT, MOD_TILE, NULL, ModsCount() ? FRAMED : 0, (void *)OnMod);
        count = M_TILES + tiles + 1;
        first = ModsCount() ? M_TILES : count - 1;
    }
    /* the way out is the last of every window, at its right */
    g_win.bottom = high - 24;
    g_win.across = right - 120;
    FormPut(g_rows, count - 1, ROW_BUTTON, g_win.across, g_win.bottom, 120, 24, W(page == GATHER && !g_win.from_level ? W_CANCEL : W_BACK), FRAMED, (void *)OnBack);
    form = FormMake(g_class, W(page == MODS ? W_MODS_TITLE : W_NET_TITLE), WIDE + 12, high + 36, g_rows, count, OnClosed);
    if (!form)
    {
        g_win.page = NONE;
        MenuFree(menu);
        return;
    }
    g_win.form = form;
    if (page == MODS)
        Tiles();
    for (i = 0; page == FIND && i < TILES; i++)
        Off(F_TILES + i, !g_kept.last[i][0]);
    if (page == GATHER && !g_win.from_level)
    {
        Off(G_NEW, !NetHosts());
        Off(G_ON_WITH, !NetHosts() || !MenuAble(menu, 2));
    }
    FormShow(form, first);
    g_win.pictures = 0;
    MenuCover(menu);
    Log("menu window %d at %d %d size %d %d unit %d", page, I32AT(form, 0x20), I32AT(form, 0x24), I32AT(form, 0x28), I32AT(form, 0x2C), I32AT(GAME(UNIT), 0));
    if (!g_watched)
    {
        g_watched = 1;
        Mainly(Watch, NULL);
    }
}

/* he has come back into the first menu without a hero, and the game together still waits for him: its window opens again */
int MenuGather(void)
{
    BYTE *menu = PTRAT(GAME(0x4F0170), 0);
    if (!menu || !menu[0x79] || I32AT(menu, 0x208) != 0 || U32AT(GAME(STATE), 0) != 1 || MenuShown())
        return 0;
    Open(menu, GATHER);
    return g_win.form != NULL;
}

/* ------------------------------------------------------------------ what happens meanwhile: once a frame of the main loop while a window is open */

/* the host has said no: back to the first window, with the reason over it */
static void Refused(const char *no)
{
    static char text[1500];
    const char *his = strchr(no, '\n');
    Log("menu not let in: %.*s", (int)strcspn(no, "\n"), no);
    if (strncmp(no, "content", 7))
    {
        Says(W(W_NOT_IN), "%s", W(!strncmp(no, "full", 4) ? W_FULL : W_VERSION));
        return;
    }
    ModsDiffer(his ? his + 1 : "", WordsRussian(), text, sizeof text);
    if (ModsThere() && !ModsTrial())
        strcat_s(text, sizeof text, W(W_OPEN_MODS));
    Boxed(W(W_NOT_IN), text, ModsThere() && !ModsTrial() ? ASK_MODS : ASK_NOTHING);
}

static void Gathers(void)
{
    static char no[MOST_ABOUT + 16];
    const char *said = g_win.from_level ? NULL : NetHears();
    int tries = 0, state = WireState(&tries), i, h, host = NetHosts();
    if (!NetOn() && g_win.from_level)
    {
        FormClose(g_win.form);
        return;
    }
    if (!NetOn() || (!host && said))
    {
        strncpy_s(no, sizeof no, said ? said : "", _TRUNCATE);
        NetEnd();
        Turn(FIND);
        if (no[0])
            Refused(no);
        return;
    }
    if (!host && !g_win.from_level && state != WIRE_IN && tries >= (g_win.was_in ? 6 : 4))
    {
        int port = 27960;
        char at[WHERE];
        NetOffered(&port, NULL);
        Address(g_to, at, sizeof at, &port);
        NetEnd();
        Turn(FIND);
        if (g_win.was_in)
            Says(W(W_NET_TITLE), "%s", W(W_GONE));
        else
            Says(W(W_NET_TITLE), W(W_SILENT), g_to, port);
        return;
    }
    g_win.was_in |= state == WIRE_IN;
    for (i = h = 0; i < MAX_PLAYERS; i++)
        if (WireHere(i))
            h = (int)Hash((DWORD)h + i + 1 + (i != WireMe() ? WireTrip(i) / 3 * 64 : 0), WireName(i), strlen(WireName(i)));
    h = (int)Hash((DWORD)h, &state, sizeof state) + tries;
    if (h != g_win.seen)
    {
        g_win.seen = h;
        if (!g_win.from_level)
        {
            Off(G_NEW, !host && state != WIRE_IN);
            Off(G_ON_WITH, (!host && state != WIRE_IN) || !MenuAble(g_win.menu, 2));
        }
        FormAnew();
    }
}

static void Finds(void)
{
    int port = 27960, i, h = 0, n;
    NearGame *g;
    const char *where;
    NetOffered(&port, NULL);
    n = WireSeek(NetAt(), port, NetPrint(), g_near, MOST_NEAR);
    for (i = 0; i < MOST_NEAR; i++)
        if (g_near[i].seen)
            h = (int)Hash((DWORD)(h + g_near[i].port + g_near[i].players * 8 + g_near[i].same), g_near[i].name, NAME);
    h += n + 1;
    if (h != g_win.seen)
    {
        g_win.seen = h;
        Log("menu sees %d games", n);
        for (i = 0; i < TILES; i++)
            Off(F_TILES + i, !Offers(i, &g, &where));
        FormAnew();
    }
}

static void Checks(void)
{
    int go = ModsReady();
    const char *note;
    if (!go)
        return;
    g_checks = 0;
    if (go > 0)
    {
        /* what EXIT of the first menu does: the game ends by its own way, its settings are written */
        *GAME(0x49A340) = 1;
        return;
    }
    note = ModsNote(WordsRussian());
    Says(W(W_MODS_TITLE), "%s", note ? note : W(W_NO_HELPER));
    if (g_win.form && g_win.page == MODS)
        Tiles();
}

/* files of mods the player has put into the folder come into the list by themselves */
static void Reads(void)
{
    static ULONGLONG looked;
    int before = g_watched, count = ModsCount();
    if (GetTickCount64() - looked < 400)
        return;
    looked = GetTickCount64();
    g_watched = ModsLook(WordsRussian()) ? 2 : 1;
    if (count != ModsCount() && !g_win.box)
        Turn(MODS);
    else if (before != g_watched)
        Tiles();
}

static char Watch(void *data)
{
    (void)data;
    /* (a busy computer draws one in seconds, and what was pressed before he saw the window is heard only then) */
    if (g_win.form && g_win.pictures < 2)
    {
        g_win.pictures++;
        g_win.shown = GetTickCount();
    }
    __try
    {
        if (g_checks)
            Checks();
        else if (g_win.form && g_win.page == FIND)
            Finds();
        else if (g_win.form && g_win.page == GATHER)
            Gathers();
        else if (g_win.form && g_win.page == MODS)
            Reads();
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("menu fault watching");
    }
    if (!g_win.form && !g_win.next && !g_checks)
    {
        g_watched = 0;
        return 0;
    }
    Mainly(Watch, NULL);
    return 0;
}

/* ------------------------------------------------------------------ the way in */

static void OnNetItem(BYTE *menu) { Open(menu, U32AT(GAME(STATE), 0) == 3 ? GATHER : FIND); }
static void OnModsItem(BYTE *menu) { Open(menu, MODS); }

/* what the helper had to say, over the first menu */
static char Note(void *data)
{
    static ULONGLONG began;
    BYTE *menu = PTRAT(GAME(0x4F0170), 0);
    const char *note;
    (void)data;
    if (!began)
        began = GetTickCount64();
    if (GetTickCount64() - began > 120000)
        return 0;
    /* (the game shows its own pictures first) */
    if (U32AT(GAME(STATE), 0) != 1 || !menu || !menu[0x79] || GetTickCount64() - began < 1500 || MenuShown())
    {
        Mainly(Note, NULL);
        return 0;
    }
    note = ModsNote(WordsRussian());
    if (note)
        Says(W(W_MODS_TITLE), "%s", note);
    return 0;
}

void MenusStart(BYTE *image, const wchar_t *dir)
{
    MenuItem net = {NULL, NULL, 0, 2, NetThere, NULL, OnNetItem}, playing = {NULL, NULL, 2, 1, NetOn, NetOn, OnNetItem}, mods = {NULL, NULL, 0, 3, NULL, NULL, OnModsItem};
    int i, k, offered = NetOffered(NULL, NULL);
    if ((!offered && !ModsThere()) || !FormsReady(image) || !QueuesReady())
        return;
    for (i = 0; i < WORDS; i++)
        for (k = 0; k < 2; k++)
        {
            wchar_t wide[400];
            char text[800];
            MultiByteToWideChar(CP_UTF8, 0, k ? Words[i].english : Words[i].russian, -1, wide, 400);
            WideCharToMultiByte(1251, 0, wide, -1, text, sizeof text, "?", NULL);
            g_words[i][k] = GameString(text, (int)strlen(text));
        }
    _snwprintf_s(g_kept_at, MAX_PATH, _TRUNCATE, L"%s\\Userdata\\eck_together.txt", dir);
    KeptRead();
    FormClass(g_class, OnPaint);
    net.russian = g_words[W_NET][0];
    net.english = g_words[W_NET][1];
    /* (an item is known by its words: the same ones, but others) */
    playing.russian = Own(g_words[W_NET][0]);
    playing.english = Own(g_words[W_NET][1]);
    mods.russian = g_words[W_MODS][0];
    mods.english = g_words[W_MODS][1];
    if (offered)
    {
        MenuAdd(&net);
        MenuAdd(&playing);
    }
    ModsWatch("network", OnOffers);
    ModsWatch("saves", OnOffers);
    if (ModsThere())
    {
        MenuAdd(&mods);
        Mainly(Note, NULL);
    }
    Log("menu on net=%d (now %d) mods=%d", offered, NetThere(), ModsThere() ? ModsCount() : -1);
}
