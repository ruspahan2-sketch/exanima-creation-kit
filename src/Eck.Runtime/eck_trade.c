/*
 * Traders (0.9.72, the user's points 60 and 62): a creature of a level sells and buys things, and what he has on sale changes as time goes.
 *
 * The window is the game's own: that of the shop of its arenas (TShopWindow, SG_TradeSystem; FUN_10019c470). It asks for nothing of the arena: a list of things by their numbers, the record of
 * the player's character (0x4F0890, in a story as well) and the money (0x2BB520, which a story never touches). What is bought goes into his bag, what is sold leaves the bag, his clothes or his
 * hands, all by the game's own code (FUN_10019b700). Ours is what stands round it: who trades and with what (eck_trade.txt), the prices of his, his money and the player's, when his things change,
 * and all of it in the saves (eck_keep.c).
 *
 * The things are made as the shop of the arenas makes them (FUN_10019ae50): a weapon and a garment get a number of their own in the level's base of things, their parts, cloth, quality and wear are
 * thrown by the game's dice; the rest go by the numbers of the game's base. Both bases of a save are written whole, so the numbers stay good for as long as the level is in the save.
 *
 * The money is counted as the shop does it: 12 coppers — a silver coin, 12 silver ones — a gold coin. A story has no money of its own, only a silver coin that lies about as a thing.
 *
 * What it changes in the game's memory: the pointer of the script function GameEvent (a phrase of a talk opens the trade by it), the first bytes of the function that shows the card of a thing (a
 * trader's price stands in it) and, while his window is open, in it the two functions that count the prices and the one that hears that it closes, and the pointer of what uses a thing by a double
 * click: a salve that lies at him is not the player's. The research: research/evidence/trade_report.md.
 */
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include "eck_net.h"
#include "eck_mend.h"
#include "eck_keep.h"
#include "eck_trade.h"

#define RECORD 0x4F0890         /* the record of the player's own character */
#define MONEY 0x2BB520          /* what the shop counts with: coppers and silver a byte each, gold two */
#define PAUSES 0x499860         /* above 0 the world stands */
#define ROOT 0x4997A0           /* whose the windows are */
#define SHOP_WINDOW 0xCE1C2023u
#define TALK_OPEN 0x569FE0
#define STATE 0x4EFF70          /* 3 — in the game */
#define MODE 0x2B7540           /* 4 — a story */
#define USES 0x4EFA90           /* what a double click on a thing in a list does (FUN_10011cd50): the thing, its row's number, its place from 1, the list */
#define EVENTS 0x56A0E0         /* the functions of the scripts: how many, +0x10 — {name, its length, the function} */
#define GAME_EVENT 0x12B2A0
#define BASE 0x4EF920           /* the game's base of things: +8 how many, +0x10 {number, kinds, place, size} */

/* the parts of a thing */
#define PART_BASE 0x10000000    /* +0x18 — marks: 1 — every one has a number of its own; +0x1C — what it was made of */
#define PART_THING 0x100000     /* +0x26 — its price */
#define PART_GARMENT 0x1000
#define PART_WEAPON 0x4000
#define OWN_NUMBER 0xC0000000u  /* of the level's base or of the world's */

/* the window: its lists (FUN_10019bda0). A list has +0x158 how many, +0x160 {x, y, number, picture, state, 0} */
#define LIST_BAG 0x170
#define LIST_BUYS 0x188
#define LIST_SELLS 0x190
#define SUM_BUYS 0x1A0
#define SUM_SELLS 0x1A4

static const Site Places[] = {
    {"Queue", 0x1A890, 24, "53 57 56 48 8D 64 24 E0 48 89 CB 48 89 D6 4C 89 C7 48 83 BB 08 08 00 00"},
    {"ShopOpen", 0x19C470, 24, "53 57 56 41 54 41 55 48 8D A4 24 60 FF FF FF 48 89 CE 89 D7 45 88 C5 48"},
    {"ShopSums", 0x19BBD0, 24, "53 56 48 8D 64 24 D8 48 89 CB 48 8B 83 98 00 00 00 48 8D 48 38 8B 93 A4"},
    {"ShopBuys", 0x19BA80, 24, "53 57 56 41 54 41 55 41 56 48 8D 64 24 D8 48 89 CB 45 31 E4 8B 83 58 01"},
    {"ShopSells", 0x19BB20, 24, "53 57 56 41 54 41 55 41 56 48 8D 64 24 D8 48 89 CB 45 31 E4 8B 83 58 01"},
    {"ShopShut", 0x19C1D0, 24, "53 56 48 8D 64 24 D8 48 89 CB 48 89 D6 48 83 BB 60 01 00 00 00 74 0D 48"},
    {"MakeGarment", 0x19AC80, 24, "53 56 48 8D 64 24 A8 66 0F 7F 74 24 40 E8 DE 86 F6 FF 89 C3 48 8D 54 24"},
    {"MakeWeapon", 0x205AB0, 24, "53 57 56 41 54 48 8D 64 24 A8 89 CB 89 D6 31 FF 48 8D 54 24 38 89 D9 E8"},
    {"MakeThing", 0x103370, 24, "53 56 48 8D 64 24 C8 89 CB 31 F6 89 D8 25 00 00 00 80 76 10 89 D9 E8 85"},
    {"OwnNumber", 0x1028C0, 24, "55 48 89 E5 48 8D A4 24 70 FF FF FF 48 89 5D 90 48 89 7D 98 48 89 75 A0"},
    {"Dress", 0x136540, 24, "53 56 48 8D 64 24 C8 48 89 CB 48 8B B3 A0 10 00 00 48 8B 8B A0 10 00 00"},
    {"Unmake", 0x102520, 24, "53 57 56 48 8D 64 24 C0 89 CB 89 D8 25 00 00 00 80 76 09 48 8B 35 F6 D3"},
    {"PartOf", 0x1041B0, 24, "53 56 48 8D 64 24 C8 89 D3 48 8D 54 24 20 E8 ED FB FF FF 84 C0 75 05 31"},
    {"Price", 0x101740, 24, "66 89 C8 66 25 00 C0 66 3D 00 C0 75 0E 89 C8 25 FF 3F 00 00 69 C0 A0 05"},
    {"PriceKept", 0x1016D0, 24, "81 F9 70 FF 23 00 72 1F 41 89 C8 B8 6D C1 16 6C 41 F7 E0 44 01 C2 D1 DA"},
    {"MoneyOf", 0x101580, 24, "0F B7 41 02 48 69 C0 90 00 00 00 0F B6 51 01 48 6B D2 0C 48 01 C2 0F B6"},
    {"MoneyPut", 0x1015A0, 24, "41 89 D0 B8 39 8E E3 38 F7 E2 C1 EA 05 66 89 51 02 0F B7 41 02 69 C0 90"},
    {"Caption", 0x28E10, 24, "53 48 8D 64 24 E0 48 89 CB 48 8D 4B 10 E8 CE F2 FD FF 48 89 D9 45 31 C9"},
    {"Words", 0x80F0, 24, "53 56 48 8D 64 24 D8 48 89 CB 48 89 D6 48 3B 33 74 25 66 90 48 85 F6 74"},
    {"Realloc", 0xEE10, 16, "48 8D 64 24 D8 FF 15 1D C7 29 00 90 48 8D 64 24"},
    {"WindowOf", 0x29030, 24, "48 C7 C0 00 00 00 00 85 D2 0F 84 79 00 00 00 90 48 85 C9 74 09 4C 8B 91"},
    {"TalkShut", 0x1BFFD0, 24, "48 8D 64 24 D8 48 83 3D 53 08 33 00 00 74 15 48 8B 05 4A 08 33 00 48 C7"},
    {"Played", 0x17CF80, 24, "8B 0D 4A C8 31 00 8B 05 04 3D 37 00 48 29 C1 48 B8 CF F7 53 E3 A5 9B C4"},
    {"Hex", 0x1BC20, 24, "31 C0 83 EA 01 85 D2 0F 8C 93 00 00 00 41 B8 FF FF FF FF 0F 1F 44 00 00"},
    {"GameEvent", 0x12B2A0, 24, "53 57 56 48 8D 64 24 C0 66 0F 7F 74 24 30 BB 01 00 00 00 8B 51 60 48 8B"},
    {"Nearest", 0xBF090, 24, "53 57 56 41 54 48 8D 64 24 A8 66 0F 7F 74 24 30 66 44 0F 7F 44 24 40 31"},
    {"Card", 0x10DE60, 24, "55 48 89 E5 48 8D 64 24 90 48 89 5D B0 48 89 7D B8 48 89 75 C0 4C 89 65"},
    {"Uses", 0x11CD50, 24, "53 57 56 41 54 41 55 48 8D 64 24 E0 89 CB 89 D6 44 89 C7 4D 89 CC 89 D9"},
};

typedef struct { DWORD id; int weight; } Common;
typedef struct { DWORD id; int many; } Always;

/* what the game's shop takes: how many things, their numbers in memory of the game's own */
typedef struct { int count, rest; DWORD *things; } Stock;

#define MAX_TRADERS 64
#define MAX_COMMON 32768
#define MAX_ALWAYS 1024
#define MAX_THINGS 96           /* on sale at one trader's */

#define MAX_WAS 8

typedef struct
{
    int locale;                 /* the number of his level, the number of his record in it */
    DWORD id, was[MAX_WAS];     /* and those it had when the level was edited less: a save made then has him under one of them */
    int wases;
    int talks;                  /* 1 — a phrase of his own talk opens the trade; 0 — a double click does it at once */
    int least, most;            /* how many things he has on sale */
    float asks, gives;          /* what he asks for a thing and what he gives for one, parts of its price */
    int purse;                  /* his money, coppers; 0 — as much as is needed */
    DWORD every;                /* so many seconds of play his things change after; 0 — never */
    int common, commons, always, alwayses;
    char *name;
    /* what has become of him in this game */
    Stock stock;
    int money, known;
    DWORD changed;              /* when his things have changed last, seconds of play */
} Trader;

static Trader g_traders[MAX_TRADERS];
static int g_trader_count;
static Common g_common[MAX_COMMON];
static int g_common_count;
static Always g_always[MAX_ALWAYS];
static int g_always_count;
static struct { DWORD id; int price; } g_prices[64], g_coins[8];    /* prices of things the game gives none; coins, which are worth the same whoever has them */
static int g_price_count, g_coin_count;
static int g_start;             /* how much money a new story's character has */
static int g_told;              /* the kit's own checks: more in the log */

static volatile LONG g_on;
static int g_money;             /* the player's, coppers */
static Trader *volatile g_open; /* whose window is open */
static BYTE *volatile g_window, *volatile g_with;
static int g_buys, g_sells;
static volatile LONG g_shutting, g_asked;

enum { SAY_TRADE, SAY_FAR, SAY_BUSY, SAY_BODY, SAY_LESS, SAY_BROKE, SAY_GOLD, SAY_SILVER, SAY_COPPER, SAYS };
static const char *const SayNames[SAYS] = {"trade", "far", "busy", "body", "less", "broke", "gold", "silver", "copper"};
static char *g_say[SAYS], *g_say_en[SAYS];
#define SAY(i) (WordsEnglish() && g_say_en[i] ? g_say_en[i] : g_say[i])

/* ------------------------------------------------------------------ the kit's file */

static int Load(const wchar_t *dir)
{
    wchar_t path[MAX_PATH];
    static char line[8192];
    FILE *f;
    Trader *t = NULL;
    int number = 0;
    _snwprintf_s(path, MAX_PATH, _TRUNCATE, L"%s\\eck_trade.txt", dir);
    if (_wfopen_s(&f, path, L"rb") || !f)
        return 0;
    if (!fgets(line, sizeof line, f) || strncmp(line, "eck-trade 1", 11))
    {
        Log("trade off file=not-ours-or-newer");
        fclose(f);
        return 0;
    }
    while (fgets(line, sizeof line, f))
    {
        int n = (int)strcspn(line, "\r\n"), english, i, at = 0;
        line[n] = 0;
        number++;
        if ((english = !strncmp(line, "en ", 3)) != 0)
            memmove(line, line + 3, n - 2);
        if (!strncmp(line, "say ", 4))
        {
            for (i = 0; i < SAYS; i++)
            {
                int k = (int)strlen(SayNames[i]);
                if (!strncmp(line + 4, SayNames[i], k) && line[4 + k] == ' ')
                    (english ? g_say_en : g_say)[i] = GameString(line + 5 + k, (int)strlen(line + 5 + k));
            }
        }
        else if (!strncmp(line, "trader ", 7))
        {
            Trader one;
            t = NULL;
            memset(&one, 0, sizeof one);
            if (g_trader_count >= MAX_TRADERS ||
                sscanf_s(line + 7, "%d id %x talks %d things %d %d asks %f gives %f purse %d every %lu name %n", &one.locale, &one.id, &one.talks, &one.least, &one.most, &one.asks, &one.gives,
                         &one.purse, &one.every, &at) != 9 || at <= 0)
            {
                Log("trade bad line %d", number + 1);
                continue;
            }
            one.most = max(1, min(one.most, MAX_THINGS));
            one.least = max(0, min(one.least, one.most));
            one.common = g_common_count;
            one.always = g_always_count;
            if (line[7 + at])
                one.name = GameString(line + 7 + at, (int)strlen(line + 7 + at));
            t = &g_traders[g_trader_count++];
            *t = one;
        }
        else if (!strncmp(line, "common ", 7) && t)
        {
            /* number:weight number:weight … */
            char *p = line + 7;
            int weight;
            DWORD id;
            while (g_common_count < MAX_COMMON && sscanf_s(p, "%lu:%d%n", &id, &weight, &at) == 2)
            {
                g_common[g_common_count].id = id;
                g_common[g_common_count++].weight = weight;
                t->commons++;
                p += at;
                while (*p == ' ')
                    p++;
            }
        }
        else if (!strncmp(line, "was ", 4) && t)
        {
            if (t->wases < MAX_WAS && sscanf_s(line + 4, "%x", &t->was[t->wases]) == 1)
                t->wases++;
        }
        else if (!strncmp(line, "always ", 7) && t)
        {
            Always a;
            if (g_always_count < MAX_ALWAYS && sscanf_s(line + 7, "%lu %d", &a.id, &a.many) == 2)
            {
                g_always[g_always_count++] = a;
                t->alwayses++;
            }
        }
        else if (sscanf_s(line, "start %d", &g_start) == 1 || sscanf_s(line, "told %d", &g_told) == 1)
            continue;
        else if (!strncmp(line, "price ", 6) && g_price_count < 64)
            g_price_count += sscanf_s(line + 6, "%lu %d", &g_prices[g_price_count].id, &g_prices[g_price_count].price) == 2;
        else if (!strncmp(line, "coin ", 5) && g_coin_count < 8)
            g_coin_count += sscanf_s(line + 5, "%lu %d", &g_coins[g_coin_count].id, &g_coins[g_coin_count].price) == 2;
    }
    fclose(f);
    return g_trader_count;
}

/* ------------------------------------------------------------------ things and their prices (the main thread) */

/* the trader of a level by the number of his record, the one it has now or one it had */
static Trader *Known(int locale, DWORD id)
{
    int i, k;
    for (i = 0; i < g_trader_count; i++)
        if (g_traders[i].locale == locale && g_traders[i].id == id)
            return &g_traders[i];
    for (i = 0; i < g_trader_count; i++)
        for (k = 0; k < g_traders[i].wases; k++)
            if (g_traders[i].locale == locale && g_traders[i].was[k] == id)
                return &g_traders[i];
    return NULL;
}

static BYTE *PartOf(DWORD thing, DWORD part) { return ((BYTE * (*)(DWORD, DWORD)) GAME(0x1041B0))(thing, part); }

/* the thing of the game's base it was made of; itself, when it is one of those */
static DWORD MadeOf(DWORD thing)
{
    BYTE *base = thing & OWN_NUMBER ? PartOf(thing, PART_BASE) : NULL;
    return base ? U32AT(base, 0x1C) : thing;
}

static int CoinWorth(DWORD thing)
{
    DWORD of = MadeOf(thing);
    int i;
    for (i = 0; i < g_coin_count; i++)
        if (g_coins[i].id == of)
            return g_coins[i].price;
    return 0;
}

/* what a thing is worth at him: asks — when he sells it. A coin is worth what it is worth */
static int Worth(const Trader *t, DWORD thing, int asks)
{
    BYTE *part = PartOf(thing, PART_THING);
    int price, coin = CoinWorth(thing);
    if (coin)
        return coin;
    price = part ? ((int (*)(DWORD))GAME(0x101740))(*(WORD *)(part + 0x26)) : 0;
    if (!price)
        return 0;
    return max(1, (int)floorf(price * (asks ? t->asks : t->gives) + 0.5f));
}

/* things the game has no price for get one where it keeps the others': its windows tell it too */
static void PutPrices(void)
{
    int i, n = 0;
    for (i = 0; i < g_price_count; i++)
    {
        BYTE *part = PartOf(g_prices[i].id, PART_THING);
        if (part && !*(WORD *)(part + 0x26))
        {
            *(WORD *)(part + 0x26) = ((WORD(*)(DWORD))GAME(0x1016D0))((DWORD)g_prices[i].price);
            n++;
        }
    }
    if (n)
        Log("trade prices given=%d", n);
}

static DWORD Make(DWORD id)
{
    BYTE *base = PartOf(id, PART_BASE);
    if (!base)
        return 0;
    if (!(U32AT(base, 0x18) & 1))
        return id;
    if (PartOf(id, PART_GARMENT))
        return ((DWORD(*)(DWORD))GAME(0x19AC80))(id);
    if (PartOf(id, PART_WEAPON))
        return ((DWORD(*)(DWORD, int))GAME(0x205AB0))(id, 1);
    return ((DWORD(*)(DWORD))GAME(0x103370))(id);
}

static void Unmake(DWORD thing)
{
    if (thing & OWN_NUMBER)
        ((void (*)(DWORD))GAME(0x102520))(thing);
}

static int Dice(int below) { return below > 0 ? (int)(((unsigned)rand() << 15 | (unsigned)rand()) % (unsigned)below) : 0; }

static int CountOf(const Stock *s, DWORD id)
{
    int i, n = 0;
    for (i = 0; i < s->count; i++)
        n += MadeOf(s->things[i]) == id;
    return n;
}

static void Put(Stock *s, DWORD thing)
{
    if (thing && s->count < MAX_THINGS)
        s->things[s->count++] = thing;
}

/* a common thing is had oftener than a rare one; what lies there already, three times less often, as in the game's shop */
static DWORD Another(const Trader *t)
{
    int i, all = 0, at;
    static int weights[MAX_COMMON];
    for (i = 0; i < t->commons; i++)
    {
        const Common *c = &g_common[t->common + i];
        int k = CountOf(&t->stock, c->id);
        weights[i] = max(1, c->weight / (k > 3 ? 81 : k > 2 ? 27 : k > 1 ? 9 : k > 0 ? 3 : 1));
        all += weights[i];
    }
    at = Dice(all);
    for (i = 0; i < t->commons; i++)
        if ((at -= weights[i]) < 0)
            return g_common[t->common + i].id;
    return 0;
}

/* His things change: a part of them, those that have lain there longest, goes, and others come (the game's shop does so every day of the arena); anew — all of them. The numbers of the things are of the
   level's base, which the thread of the world's steps reads: it stands meanwhile */
static void Restock(Trader *t, int anew)
{
    volatile LONG *pauses = (volatile LONG *)GAME(PAUSES);
    Stock *s = &t->stock;
    int gone = 0, want, i, k;
    InterlockedIncrement(pauses);
    WorldStands();
    __try
    {
        gone = anew ? s->count : s->count / 4 + Dice(s->count / 4 + 1);
        for (i = 0; i < gone; i++)
            Unmake(s->things[i]);
        s->count -= gone;
        if (s->count > 0)
            memmove(s->things, s->things + gone, s->count * 4);
        ((void (*)(DWORD **, __int64))GAME(0xEE10))(&s->things, MAX_THINGS * 4);
        /* what he always has, then whatever comes */
        for (i = 0; i < t->alwayses; i++)
            for (k = CountOf(s, g_always[t->always + i].id); k < g_always[t->always + i].many; k++)
                Put(s, Make(g_always[t->always + i].id));
        want = t->least + Dice(t->most - t->least + 1);
        for (i = 0; i < 400 && s->count < want && t->commons > 0; i++)
            Put(s, Make(Another(t)));
        t->known = 1;
        /* his money comes back to what it is usually: what he has spent at once, what he has made by halves */
        t->money = anew || t->money < t->purse ? t->purse : t->money - (t->money - t->purse) / 2;
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("trade fault stock");
    }
    InterlockedDecrement(pauses);
    Log("trade stock of %X %s gone=%d now=%d", t->id, anew ? "anew" : "changes", gone, s->count);
}

/* The things he wears and carries that ought to have a number of their own and have the game's yet: so the kit dresses the hero of a new story, and so they stay till the game is saved once. The window
   gives the copies on its figure such numbers, and what is sold by them would stay on him */
static void Settle(BYTE *player, BYTE *record)
{
    static const struct { int many, list, wide; } rows[] = {{0x84, 0x88, 8}, {0xF0, 0xF8, 12}};
    int i, k, n = 0, worn = 0;
    for (k = 0; k < 2; k++)
        for (i = 0; i < (int)U32AT(record, rows[k].many); i++)
        {
            DWORD *thing = (DWORD *)(PTRAT(record, rows[k].list) + (size_t)i * rows[k].wide);
            BYTE *base = *thing && !(*thing & OWN_NUMBER) ? PartOf(*thing, PART_BASE) : NULL;
            if (!base || !(U32AT(base, 0x18) & 1))
                continue;
            *thing = ((DWORD(*)(DWORD))GAME(0x1028C0))(*thing);
            n++;
            worn += k == 0;
        }
    if (worn)
        ((void (*)(BYTE *))GAME(0x136540))(player);
    if (n)
        Log("trade settles things=%d worn=%d", n, worn);
}

static DWORD Played(void) { return ((DWORD(*)(void))GAME(0x17CF80))(); }

/* what time has done to his things since he was seen last */
static void Ready(Trader *t)
{
    DWORD now = Played(), times;
    int i, k;
    /* numbers that name nothing any more (the level is another one than the save says) */
    for (i = k = 0; i < t->stock.count; i++)
        if (PartOf(t->stock.things[i], PART_THING))
            t->stock.things[k++] = t->stock.things[i];
    t->stock.count = k;
    if (!t->known)
    {
        Restock(t, 1);
        t->changed = now;
        return;
    }
    if (now < t->changed)
        t->changed = now;
    if (!t->every || (times = (now - t->changed) / t->every) == 0)
        return;
    t->changed += times * t->every;
    if (times > 3)
        Restock(t, 1);
    else
        for (i = 0; i < (int)times; i++)
            Restock(t, 0);
}

/* ------------------------------------------------------------------ the window (the main thread) */

static int SumOf(const Trader *t, BYTE *list, int asks)
{
    BYTE *rows = PTRAT(list, 0x160);
    int n = (int)U32AT(list, 0x158), i, sum = 0;
    for (i = 0; rows && i < n && i < 4096; i++)
        sum += Worth(t, U32AT(rows, i * 0x18 + 8), asks);
    return sum;
}

/* the game shows both sums and what is left between them; he gives no more than he has */
static void Shows(BYTE *window)
{
    Trader *t = g_open;
    int gives = g_sells, less = t && t->purse > 0 && g_sells - g_buys > t->money;
    if (less)
        gives = g_buys + t->money;
    U32AT(window, SUM_BUYS) = (DWORD)g_buys;
    U32AT(window, SUM_SELLS) = (DWORD)gives;
    ((void (*)(BYTE *))GAME(0x19BBD0))(window);
    if (less && SAY(t->money > 0 ? SAY_LESS : SAY_BROKE))
        ((void (*)(BYTE *, const char *))GAME(0x28E10))(PTRAT(window, 0x98) + 0xD0, SAY(t->money > 0 ? SAY_LESS : SAY_BROKE));
}

/* in the place of the two functions the lists call when something is put into them or taken out (FUN_10019ba80, FUN_10019bb20) */
static void OnBuys(BYTE *list)
{
    BYTE *window = PTRAT(list, 0xA0);
    if (g_open)
        g_buys = SumOf(g_open, list, 1);
    Shows(window);
}

static void OnSells(BYTE *list)
{
    BYTE *window = PTRAT(list, 0xA0);
    if (g_open)
        g_sells = SumOf(g_open, list, 0);
    Shows(window);
}

/* what lies on his side is not the player's yet, what is put to be sold is not his any more: only the bag's things can be used */
static void (*g_uses)(DWORD thing, DWORD row, int at, BYTE *list);

static void OnUses(DWORD thing, DWORD row, int at, BYTE *list)
{
    BYTE *window = g_window;
    if (window && list && PTRAT(list, 0xA0) == window && list != PTRAT(window, LIST_BAG))
        return;
    g_uses(thing, row, at, list);
}

static void Uses(int ours)
{
    BYTE **what = (BYTE **)GAME(USES);
    if (ours && *what == GAME(0x11CD50))
    {
        *(void **)&g_uses = *what;
        *what = (BYTE *)OnUses;
    }
    else if (!ours && *what == (BYTE *)OnUses)
        *what = (BYTE *)g_uses;
}

/* The card of a thing (a click on it). A weapon, a garment and a shield have their price there: the whole of it for what is on sale (the mark 80000000), a quarter for the player's own; at a trader it is
   as he reckons. Other things have no price in it, his stands beside their name */
static BYTE *(*g_card)(DWORD thing, DWORD marks);

static void Named(BYTE *card, int price)
{
    static struct { WORD page, wide; DWORD rest; __int64 users, length; char text[104]; } kept[8];
    static int next;
    char *was = (char *)PTRAT(card, 0x80), *to = kept[next].text;
    int coins[3], i, n;
    if (!was || !g_say[SAY_GOLD] || !g_say[SAY_SILVER] || !g_say[SAY_COPPER])
        return;
    coins[0] = price / 144, coins[1] = price % 144 / 12, coins[2] = price % 12;
    n = sprintf_s(to, sizeof kept[0].text, "%.40s:", was);
    for (i = 0; i < 3; i++)
        if (coins[i])
            n += sprintf_s(to + n, sizeof kept[0].text - n, " %d %.12s", coins[i], SAY(SAY_GOLD + i));
    kept[next].wide = 1;
    kept[next].users = -1;
    kept[next].length = n;
    ((void (*)(void *, const char *))GAME(0x80F0))(card + 0x80, to);
    next = (next + 1) % 8;
}

static BYTE *OnCard(DWORD thing, DWORD marks)
{
    Trader *t = g_open;
    BYTE *part = t ? PartOf(thing, PART_THING) : NULL, *card;
    int sells = (marks & 0x80000000u) != 0, price;
    WORD was;
    if (!part)
        return g_card(thing, marks);
    was = *(WORD *)(part + 0x26);
    price = Worth(t, thing, sells);
    *(WORD *)(part + 0x26) = ((WORD(*)(DWORD))GAME(0x1016D0))((DWORD)price * (sells ? 1 : 4));
    card = g_card(thing, marks);
    if ((part = PartOf(thing, PART_THING)) != NULL)
        *(WORD *)(part + 0x26) = was;
    __try
    {
        if (card && !card[0x16C] && price > 0)
            Named(card, price);
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("trade fault card");
    }
    return card;
}

static int MoneyIs(void) { return (int)((__int64(*)(BYTE *))GAME(0x101580))(GAME(MONEY)); }

/* it closes: by its cross, by «Trade», with a level. The game calls it twice */
static void OnShut(BYTE *window)
{
    Trader *t = g_open;
    int money = MoneyIs();
    if (!t || window != g_window)
        return;
    g_open = NULL;
    g_window = NULL;
    Uses(0);
    if (money != g_money && t->purse > 0)
        t->money = max(0, t->money + g_money - money);
    Log("trade shut %X money=%d was=%d his=%d things=%d", t->id, money, g_money, t->money, t->stock.count);
    g_money = money;
}

static char Opens(void *data)
{
    Trader *t = (Trader *)data;
    __try
    {
        BYTE *window = NULL;
        if (!PTRAT(GAME(PLAYER), 0) || !PTRAT(GAME(RECORD), 0) || U32AT(GAME(STATE), 0) != 3 || U32AT(GAME(MODE), 0) != 4 || t->locale != *(int *)GAME(LOCALE) ||
            ((BYTE * (*)(BYTE *, DWORD)) GAME(0x29030))(PTRAT(GAME(ROOT), 0), SHOP_WINDOW))
            __leave;
        if (*GAME(TALK_OPEN))
            ((void (*)(void))GAME(0x1BFFD0))();
        PutPrices();
        Settle(PTRAT(GAME(PLAYER), 0), PTRAT(GAME(RECORD), 0));
        Ready(t);
        ((void (*)(BYTE *, DWORD))GAME(0x1015A0))(GAME(MONEY), (DWORD)g_money);
        g_buys = g_sells = 0;
        g_open = t;
        window = ((BYTE * (*)(Stock *, DWORD, __int64)) GAME(0x19C470))(&t->stock, (DWORD)(t->id * 31 + t->changed), 0);
        if (!window || PTRAT(PTRAT(window, LIST_BUYS), 0x1D0) != GAME(0x19BA80) || PTRAT(PTRAT(window, LIST_SELLS), 0x1D0) != GAME(0x19BB20))
        {
            g_open = NULL;
            Log("trade no window");
            __leave;
        }
        g_window = window;
        PTRAT(PTRAT(window, LIST_BUYS), 0x1D0) = (BYTE *)OnBuys;
        PTRAT(PTRAT(window, LIST_SELLS), 0x1D0) = (BYTE *)OnSells;
        PTRAT(window, 0x108) = (BYTE *)OnShut;
        Uses(1);
        if (t->name)
            ((void (*)(void *, const char *))GAME(0x80F0))(window + 0x80, t->name);
        Log("trade opens %X things=%d money=%d his=%d played=%lu", t->id, t->stock.count, g_money, t->money, Played());
        if (g_told)
        {
            int i;
            for (i = 0; i < t->stock.count; i++)
                Log("trade thing %X of %u price %d asks %d", t->stock.things[i], MadeOf(t->stock.things[i]),
                    ((int (*)(DWORD))GAME(0x101740))(PartOf(t->stock.things[i], PART_THING) ? *(WORD *)(PartOf(t->stock.things[i], PART_THING) + 0x26) : 0), Worth(t, t->stock.things[i], 1));
        }
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("trade fault window");
    }
    InterlockedExchange(&g_asked, 0);
    return 0;
}

static char Shuts(void *data)
{
    (void)data;
    __try
    {
        BYTE *window = g_window;
        if (window)
            ((void (*)(BYTE *, __int64))PTRAT(PTRAT(window, 0), 200))(window, 0);
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("trade fault shut");
    }
    InterlockedExchange(&g_shutting, 0);
    return 0;
}

/* ------------------------------------------------------------------ who trades (the world's thread) */

static Trader *Of(BYTE *who)
{
    BYTE *record = who ? PTRAT(who, 0x10A0) : NULL;
    return g_on && record ? Known(*(int *)GAME(LOCALE), U32AT(record, 0x124)) : NULL;
}

int TradeOn(void) { return g_on != 0; }

int TradeWith(BYTE *who)
{
    Trader *t = Of(who);
    return !t || !Alive(who) ? 0 : t->talks ? 2 : 1;
}

char *TradeWords(BYTE *who, char **name)
{
    Trader *t = Of(who);
    *name = t ? t->name : NULL;
    return t && !t->talks ? SAY(SAY_TRADE) : NULL;
}

int TradeIsOpen(void) { return g_window != NULL; }

static float Apart(BYTE *a, BYTE *b)
{
    float x = F32AT(a, 0xADC) - F32AT(b, 0xADC), z = F32AT(a, 0xAE4) - F32AT(b, 0xAE4);
    return sqrtf(x * x + z * z);
}

/* he fights, or somebody fights him: whom he goes for (+0xE38), the fighting stance (+0x12FE) */
static int Fights(BYTE *who) { return PTRAT(who, 0xE38) != NULL || who[0x12FE]; }

static int There(BYTE *scene, BYTE *who)
{
    static BYTE *all[1000];
    int n = People(scene, all, 1000), i;
    for (i = 0; i < n; i++)
        if (all[i] == who)
            return 1;
    return 0;
}

#define LIES 0xA00              /* who has fallen, who is unconscious (+0xDF4): neither trades */
#define NEAR_BY 450.0f          /* he sells to whom he can hand the thing over */
#define GONE 900.0f

static char Asks(void *data)
{
    BYTE *who = (BYTE *)data;
    int no = -1;
    __try
    {
        BYTE *player = PTRAT(GAME(PLAYER), 0), *scene = player ? SceneOf(player) : NULL;
        Trader *t = scene && There(scene, who) ? Of(who) : NULL;
        if (!t || !Alive(who) || !Alive(player) || (U32AT(who, 0xDF4) & LIES) || (U32AT(player, 0xDF4) & LIES))
            __leave;
        if (PTRAT(GAME(POSSESSED), 0))
            no = SAY_BODY;
        else if (Fights(who) || player[0x12FE] || ((FeelingFn)GAME(0xA9C80))(who, player) < -10)
            no = SAY_BUSY;
        else if (Apart(who, player) > NEAR_BY)
            no = SAY_FAR;
        else
        {
            g_with = who;
            ((QueueFn)GAME(0x1A890))(GAME(MAIN_QUEUE), Opens, t);
            return 0;
        }
        Log("trade not now %X: %s", t->id, SayNames[no]);
        PlayTell(SAY(no));
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("trade fault asks");
    }
    InterlockedExchange(&g_asked, 0);
    return 0;
}

void TradeAsk(BYTE *who)
{
    if (g_on && who && !g_window && !InterlockedExchange(&g_asked, 1))
        ((QueueFn)GAME(0x1A890))(GAME(SIM_QUEUE), Asks, who);
}

BYTE *TradeNearest(void)
{
    BYTE *who = g_on ? ((BYTE * (*)(void)) GAME(0xBF090))() : NULL;
    return who && TradeWith(who) ? who : NULL;
}

/* while the window is open: a trader who was killed or has to fight sells nothing, nor does one the player has gone away from */
static char Watch(void *data)
{
    __try
    {
        BYTE *who = g_with, *player = PTRAT(GAME(PLAYER), 0), *scene = player ? SceneOf(player) : NULL;
        if (g_window && (!player || !scene || !There(scene, who) || !Alive(who) || !Alive(player) || ((U32AT(who, 0xDF4) | U32AT(player, 0xDF4)) & LIES) || Fights(who) || player[0x12FE] || Apart(who, player) > GONE) &&
            !InterlockedExchange(&g_shutting, 1))
        {
            Log("trade ends: he cannot");
            ((QueueFn)GAME(0x1A890))(GAME(MAIN_QUEUE), Shuts, NULL);
        }
    }
    __except (EXCEPTION_EXECUTE_HANDLER)
    {
        Log("trade fault watch");
        return 0;
    }
    ((QueueFn)GAME(0x1A890))(GAME(SIM_QUEUE), Watch, data);
    return 0;
}

/* a phrase of a talk: «GameEvent(EC7ADE);», a number the game has no event of — with the module off nothing happens. Actor[0] is who talks with the player (the context: +0x18 how many, +0x20 who; the
   words in the brackets at +0x58, +0x60) */
static __int64 (*g_game_event)(BYTE *context);

static __int64 OnGameEvent(BYTE *context)
{
    DWORD number = ((DWORD(*)(BYTE *, int))GAME(0x1BC20))(PTRAT(context, 0x58), (int)U32AT(context, 0x60));
    BYTE **actors = (BYTE **)PTRAT(context, 0x20);
    if (number != TRADE_EVENT)
        return g_game_event(context);
    if (actors && (int)U32AT(context, 0x18) > 0)
    {
        BYTE *who = actors[0];
        if (!TradeWith(who) && (int)U32AT(context, 0x18) > 1)
            who = actors[1];
        TradeAsk(who);
    }
    return 1;
}

/* ------------------------------------------------------------------ in the saves */

/* the player's money, how many traders; each: his level, number, money, when his things have changed, how many of them, their numbers */
static int KeptWrite(DWORD *to)
{
    int i, n = 2, many = 0;
    to[0] = (DWORD)(g_window ? MoneyIs() : g_money);
    for (i = 0; i < g_trader_count; i++)
    {
        const Trader *t = &g_traders[i];
        if (!t->known)
            continue;
        to[n++] = (DWORD)t->locale;
        to[n++] = t->id;
        to[n++] = (DWORD)t->money;
        to[n++] = t->changed;
        to[n++] = (DWORD)t->stock.count;
        if (t->stock.count > 0)
            memcpy(to + n, t->stock.things, t->stock.count * 4);
        n += t->stock.count;
        many++;
    }
    to[1] = (DWORD)many;
    Log("trade saved money=%lu traders=%d", to[0], many);
    return n;
}

static void Forget(void)
{
    int i;
    for (i = 0; i < g_trader_count; i++)
    {
        /* (their numbers were of the levels that have gone with the game before) */
        g_traders[i].known = g_traders[i].stock.count = 0;
        g_traders[i].changed = 0;
    }
    g_money = g_start;
}

static void KeptRead(const DWORD *from, int words)
{
    int n = 2, many;
    Forget();
    if (words < 2)
    {
        Log("trade read none money=%d", g_money);
        return;
    }
    g_money = (int)from[0];
    for (many = (int)from[1]; many > 0 && n + 5 <= words; many--)
    {
        int count = (int)from[n + 4];
        Trader *t;
        if (count < 0 || count > MAX_THINGS || n + 5 + count > words)
            break;
        if ((t = Known((int)from[n], from[n + 1])) != NULL)
        {
            ((void (*)(DWORD **, __int64))GAME(0xEE10))(&t->stock.things, MAX_THINGS * 4);
            memcpy(t->stock.things, from + n + 5, count * 4);
            t->stock.count = count;
            t->money = (int)from[n + 2];
            t->changed = from[n + 3];
            t->known = 1;
        }
        n += 5 + count;
    }
    Log("trade read money=%d traders=%lu", g_money, from[1]);
}

static void KeptAnew(void)
{
    Forget();
    Log("trade new game money=%d", g_money);
}

static const KeptPart Kept = {"_eck_trade", 0x31525445u /* ETR1 */, 2 + MAX_TRADERS * (5 + MAX_THINGS), KeptWrite, KeptRead, KeptAnew};

/* ------------------------------------------------------------------ the way in */

/* in the main thread */
static char Hook(void *data)
{
    int n = (int)U32AT(GAME(EVENTS), 0), i, phrase = 0;
    BYTE *list = PTRAT(GAME(EVENTS), 0x10);
    (void)data;
    for (i = 0; list && i < n && i < 256; i++)
        if (PTRAT(list, i * 0x18 + 0x10) == GAME(GAME_EVENT))
        {
            *(void **)&g_game_event = PTRAT(list, i * 0x18 + 0x10);
            PTRAT(list, i * 0x18 + 0x10) = (BYTE *)OnGameEvent;
            phrase = 1;
        }
    g_money = g_start;
    if (!KeepWith(&Kept))
        Log("trade not kept in saves");
    *(void **)&g_card = Detour(0x10DE60, 9, (void *)OnCard);
    InterlockedExchange(&g_on, 1);
    Log("trade on traders=%d common=%d always=%d phrase=%d money=%d", g_trader_count, g_common_count, g_always_count, phrase, g_money);
    ((QueueFn)GAME(0x1A890))(GAME(SIM_QUEUE), Watch, NULL);
    return 0;
}

/* called once from the module's thread */
void TradeStart(BYTE *image, const wchar_t *dir)
{
    if (!Load(dir) || !PlacesRight(image, Places, sizeof Places / sizeof Places[0], "trade") || !GamePlaces() || !QueuesReady())
        return;
    srand((unsigned)GetTickCount64());
    ((QueueFn)GAME(0x1A890))(GAME(MAIN_QUEUE), Hook, NULL);
}
