/*
 * What the kit's own windows in the game are made of: eck_form.h. The research: research/evidence/slots_report.md (the forms), net_report.md (the lines one types into).
 */
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <math.h>
#include <stdarg.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include "eck_form.h"

static const Site Places[] = {
    {"Words", 0x80F0, 24, "53 56 48 8D 64 24 D8 48 89 CB 48 89 D6 48 3B 33 74 25 66 90 48 85 F6 74"},
    {"Form", 0x2A8A0, 24, "55 48 89 E5 48 8D 64 24 C0 48 89 4D E8 48 89 55 F0 4C 89 45 F8 48 83 7D"},
    {"Rows", 0x2B200, 24, "53 57 56 41 54 48 8D 64 24 D8 48 89 CB 48 89 D6 44 89 C7 45 88 CC 80 BB"},
    {"Show", 0x29470, 24, "53 57 56 48 8D 64 24 E0 48 89 CB 40 88 D6 48 83 BB A0 00 00 00 00 75 11"},
    {"Pad", 0x22C740, 24, "53 57 56 41 54 41 55 48 8D 64 24 E0 49 89 CD 89 D3 45 89 C4 80 3D 75 5F"},
    {"Close", 0x2C410, 24, "55 48 89 E5 48 8D 64 24 B0 48 89 5D D0 48 89 75 D8 48 89 4D F0 48 89 55"},
    {"FormPaint", 0x2F060, 24, "53 57 56 48 8D 64 24 E0 48 89 CB B9 10 00 00 00 E8 3B 53 1E 00 8B BB 90"},
    {"Front", 0x28A10, 10, "48 89 0D 69 20 47 00 88 D0 C3"},
    {"ToFront", 0x29D90, 24, "53 57 56 41 54 48 8D 64 24 D8 48 89 CB 89 D6 48 89 DF 48 89 DA 48 8D 0D"},
    {"DarkTheme", 0x223A10, 24, "48 8D 64 24 D8 48 83 3D 13 E8 38 00 00 75 71 E8 9C FF FF FF 48 8B 05 B5"},
    {"Anew", 0x26140, 8, "83 0D 19 45 47 00 03 C3"},
    {"Font", 0x27080, 24, "48 8D 64 24 D8 48 89 C8 48 89 05 E1 35 47 00 48 8B 40 30 48 3B 05 66 45"},
    {"Text", 0x27180, 24, "53 57 56 41 54 48 8D 64 24 98 66 0F 7F 74 24 20 66 44 0F 7F 44 24 30 66"},
    {"Mode", 0x2143B0, 24, "48 8D 64 24 D8 89 C8 3B 05 F3 DD 39 00 0F 84 09 01 00 00 90 89 05 E6 DD"},
    {"Quad", 0x216C70, 24, "55 48 89 E5 48 8D A4 24 70 FF FF FF 48 89 5D 90 48 89 7D 98 48 89 75 A0"},
    {"Colour", 0x1F9AD0, 24, "88 0D BA 52 3B 00 88 15 B5 52 3B 00 44 88 05 AF 52 3B 00 44 88 0D A9 52"},
};

typedef void (*WordsFn)(void *place, const char *words);
typedef BYTE *(*FormFn)(void *class_, __int64 make, BYTE *parent);
typedef void (*RowsFn)(BYTE *form, void *rows, int last, char own);
typedef void (*QuadFn)(float x0, float y0, float x1, float y1, const Rgba *top, const Rgba *above, const Rgba *below, const Rgba *bottom);

int FormsReady(const BYTE *image)
{
    static const struct { int slot; DWORD was; } ways[] = {{0x1A0, 0x2F060}, {0xC8, 0x2C410}, {0xF8, 0x2B200}};
    int i;
    if (!PlacesRight(image, Places, sizeof Places / sizeof Places[0], "windows"))
        return 0;
    for (i = 0; i < 3; i++)
        if (PTRAT(GAME(FORM), ways[i].slot) != GAME(ways[i].was))
        {
            Log("windows off way=%X", ways[i].slot);
            return 0;
        }
    return 1;
}

void FormClass(BYTE own[0x200], FormFn_ paint)
{
    memcpy(own, GAME(FORM), FORM_CLASS);
    PTRAT(own, 0x1A0) = (BYTE *)paint;
}

void FormPaint(BYTE *form) { ((FormFn_)GAME(0x2F060))(form); }
void FormAnew(void) { ((void (*)(void))GAME(0x26140))(); }
void FormClose(BYTE *form) { ((void (*)(BYTE *, __int64))PTRAT(PTRAT(form, 0), 0xC8))(form, 0); }
BYTE *FormRow(BYTE *form, int i) { return i >= 0 && i <= I32AT(form, 0x90) ? PTRAT(form, 0x98) + (SIZE_T)i * ROW : NULL; }

/* the game counts the lines of a window by four pixels (FUN_100033c90) */
void FormPut(void *rows, int i, int kind, int x, int y, int w, int h, const char *text, DWORD flags, void *done)
{
    BYTE *row = (BYTE *)rows + (SIZE_T)i * ROW;
    memset(row, 0, ROW);
    *(WORD *)row = (WORD)kind;
    *(WORD *)(row + 2) = (WORD)(0x200 + i);
    I16AT(row, 4) = (short)x;
    I16AT(row, 6) = (short)(h > 0x20 ? (y + 4) / 4 : (y + ((h - 16) >> 1)) / 4);
    I16AT(row, 8) = (short)w;
    I16AT(row, 0xA) = (short)h;
    PTRAT(row, 0x10) = (BYTE *)text;
    U32AT(row, 0x18) = flags;
    PTRAT(row, 0x28) = (BYTE *)done;
}

BYTE *FormMake(BYTE *class_, const char *title, int w, int h, void *rows, int count, FormFn_ closed)
{
    BYTE *screen = PTRAT(GAME(SCREEN), 0), *form = screen ? ((FormFn)GAME(0x2A8A0))(GAME(FORM), 1, screen) : NULL;
    if (!form)
        return NULL;
    PTRAT(form, 0) = class_;
    I32AT(form, 0x28) = w;
    I32AT(form, 0x2C) = h;
    ((WordsFn)GAME(0x80F0))(form + 0x80, title);
    PTRAT(form, 0x130) = ((BYTE * (*)(void)) GAME(0x223A10))();
    U32AT(form, 0x64) |= 0x1000;
    U32AT(form, 0x5C) = 0xB810;
    U32AT(form, 0x68) |= 0x120;
    ((RowsFn)PTRAT(PTRAT(form, 0), 0xF8))(form, rows, count - 1, 0);
    PTRAT(form, 0x108) = (BYTE *)closed;
    return form;
}

void FormShow(BYTE *form, int first)
{
    ((void (*)(BYTE *, char))GAME(0x29470))(form, 1);
    ((void (*)(BYTE *, DWORD, int))GAME(0x22C740))(form, 0, first + 1);
}

void FormFront(BYTE *form)
{
    ((void (*)(BYTE *))GAME(0x28A10))(form);
    ((void (*)(BYTE *, int))GAME(0x29D90))(form, -1);
}

/* ------------------------------------------------------------------ letters */

void LineSay(Line *l, const char *format, ...)
{
    va_list args;
    int n;
    va_start(args, format);
    n = _vsnprintf_s(l->text, sizeof l->text, _TRUNCATE, format, args);
    va_end(args);
    l->page = 0;
    l->size = 1;
    l->rest = 0;
    l->owners = -1;
    l->length = n >= 0 ? n : (int)strlen(l->text);
}

int LineWide(BYTE *font, const Line *l)
{
    int w = 0;
    __int64 i;
    for (i = 0; i < l->length; i++)
        w += *(short *)(font + 0x50 + (BYTE)l->text[i] * 2);
    return w;
}

void LineFit(BYTE *font, Line *l, int wide)
{
    if (LineWide(font, l) <= wide)
        return;
    while (l->length > 1 && LineWide(font, l) > wide - 12)
        l->text[--l->length] = 0;
    while (l->length > 1 && l->text[l->length - 1] == ' ')
        l->text[--l->length] = 0;
    strcat_s(l->text, sizeof l->text, "...");
    l->length += 3;
}

void LineWrite(float x, float y, const Line *l, Rgba c)
{
    if (l->length <= 0)
        return;
    ((void (*)(BYTE, BYTE, BYTE, BYTE))GAME(0x1F9AD0))(c.r, c.g, c.b, c.a);
    ((__int64 (*)(float, float, const char *))GAME(0x27180))(floorf(x), floorf(y), l->text);
}

int TextWrap(BYTE *font, const char *text, int wide, char out[][160], int most)
{
    int n = 0;
    while (*text && n < most)
    {
        int len = 0, best = 0, w = 0;
        while (text[len] && text[len] != '\n' && len < 158)
        {
            w += *(short *)(font + 0x50 + (BYTE)text[len] * 2);
            if (w > wide && best)
                break;
            len++;
            if (text[len] == ' ' || !text[len] || text[len] == '\n')
                best = len;
        }
        if (text[len] && text[len] != '\n' && best)
            len = best;
        memcpy(out[n], text, len);
        out[n++][len] = 0;
        text += len;
        while (*text == ' ')
            text++;
        if (*text == '\n')
            text++;
    }
    return n;
}

void FormBox(float x0, float y0, float x1, float y1, Rgba c)
{
    ((QuadFn)GAME(0x216C70))(x0, y0, x1, y1, &c, &c, &c, &c);
}

void Inks(int mode, void *picture)
{
    ((void (*)(int))GAME(0x2143B0))(mode);
    if (picture)
        ((void (*)(void *))GAME(0x27080))(picture);
}
