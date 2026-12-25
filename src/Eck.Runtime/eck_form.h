/* eck_form.c: what the kit's own windows in the game are made of (eck_slots.c, eck_menu.c): a form of the game's (TGUIForm) with its rows — buttons, lines of typing —, its letters and its colours. The
   module only fills it and paints over it. All of this is for the main thread */
#pragma once
#include "eck_game.h"

#define I32AT(p, o) (*(int *)((BYTE *)(p) + (o)))
#define I16AT(p, o) (*(short *)((BYTE *)(p) + (o)))

#define FORM 0x2F8F90           /* TGUIForm */
#define FORM_CLASS 0x1C8        /* the bytes of its table */
#define SCREEN 0x49A930         /* the window of the game, whose children all others are: +0x28, +0x2C its size */
#define MOUSE 0x49A960
#define UNIT 0x2AD3F0           /* the unit of the game's windows, pixels: 4 — as they are drawn up */
#define FONT 0x49A8E0
#define THEME 0x5B2160          /* the look of the window that is being painted: +0xE4 its letters, +0xE8 the bright ones, +0xD4 the dim ones */
#define STATE 0x4EFF70          /* 1 — the first menu, 3 — in the game, 5 — «You have died» */
#define MODE 0x2B7540           /* 4 — the story */

/* a row of a form: its kind, where it is, its text, what it is marked with, what is called when it is chosen */
#define ROW 0x68
#define ROW_BUTTON 1
#define ROW_WORD 5
#define ROW_TYPING 17
#define FRAMED 0x20403300       /* a button with a frame, its words in the middle */
#define TYPED 0xC0232D          /* a line one types into; with DIGITS nothing but figures */
#define DIGITS 0x4000000
#define ROW_OFF 0x10            /* +0x1C: it cannot be chosen */
#define ROW_UNDER(row) ((U32AT(row, 0x1C) & 0xF0000) == 0x10000)       /* the mouse is over it */
#define ROW_ENTER 0x100000      /* +0x1C of a line of typing, while it calls: Enter was pressed in it */

typedef struct { BYTE r, g, b, a; } Rgba;

/* a text in a buffer as the game's language keeps it */
typedef struct { WORD page, size; DWORD rest; __int64 owners, length; char text[256]; } Line;

typedef void (*FormFn_)(BYTE *form);

int FormsReady(const BYTE *image);      /* 1 — the game's windows are as they are known here */
void FormClass(BYTE own[0x200], FormFn_ paint);         /* the class of a window: the game's, with the painting ours (it calls FormPaint first) */
void FormPaint(BYTE *form);
/* a window in the middle of the screen; the sizes are those of a unit of four pixels. The rows are taken over, the text of the title is to stay */
BYTE *FormMake(BYTE *class_, const char *title, int w, int h, void *rows, int count, FormFn_ closed);
void FormShow(BYTE *form, int first);   /* a controller begins at this row */
void FormClose(BYTE *form);
void FormAnew(void);                    /* what is on the screen is to be painted again */
BYTE *FormRow(BYTE *form, int i);       /* NULL — it has not so many */
void FormPut(void *rows, int i, int kind, int x, int y, int w, int h, const char *text, DWORD flags, void *done);
void FormFront(BYTE *form);             /* a question: nothing under it takes the mouse till it has gone */

void LineSay(Line *l, const char *format, ...);
int LineWide(BYTE *font, const Line *l);
void LineFit(BYTE *font, Line *l, int wide);            /* as much of it as goes into so many pixels */
void LineWrite(float x, float y, const Line *l, Rgba c);        /* it stands on its lower line */
int TextWrap(BYTE *font, const char *text, int wide, char out[][160], int most);        /* how many lines it takes */
void FormBox(float x0, float y0, float x1, float y1, Rgba c);
void Inks(int mode, void *picture);     /* how the next is drawn: 1 — plain colours, 2 — letters and pictures, with this font; NULL — none */
