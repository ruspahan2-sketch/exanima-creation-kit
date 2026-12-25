/*
 * The bodies follow their bones faster (0.9.76, the user's points 70 and 75).
 *
 * The game moves every corner of a body and of what it wears itself, by up to four bones, with a function call for each of the sums (FUN_1000d2a40): SEEN on the market of the island, 1.5 ms of every frame
 * for six people. Here the same is done in one go, four numbers at once: the matrices of the bones are laid out for it before, the sums are made in the order the game makes them, so the numbers are the
 * same to the last bit (a file eck_skin.txt beside the exe with «compare» has both ways worked out and says whether they are). All else of the function - whose bones, where the corners go, who is told - is
 * left to the game's own functions.
 */
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <gl/GL.h>
#include <math.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <xmmintrin.h>
#include <emmintrin.h>
#include "eck_game.h"
#include "eck_skin.h"

/* of what leads a body: its thing, how many bones, where they are, those at rest, what comes out of both; arrays of its own for the corners, or none; who is told */
#define THING 0x8
#define BONES 0x10
#define BONE_LIST 0x18
#define AT_REST 0x20
#define TURNED 0x28
#define OWN 0x30
#define CORNERS 0x38
#define WAITS 0x4C
#define TOLD 0x78
/* of the thing: its rows of numbers (the last of them; 0x18 bytes each: +4 what it is, +8 by which list of places, +0x10 the numbers), the lists; its pieces */
#define LISTS 0x270
#define ROWS_LAST 0x278
#define ROWS 0x280
#define PIECES_LAST 0x1C8
#define PIECES 0x1D0
#define CHANGED 0xE4
/* of a piece: its buffer, what there is in it (2 - normals, 8 - along the picture, 0x40 - how far a corner has come), where that begins; its first and last corner; the corners as they were, along the picture at rest */
#define BUFFER 0x14
#define HAS 0x1C
#define PLACES 0x20
#define NORMALS 0x38
#define ALONG 0x48
#define COME 0x50
#define FIRST 0xB8
#define LAST 0xBC
#define WERE 0xE0
#define ALONG_AT_REST 0xE8
#define KIND 0xF0

#define MOST_BONES 1024
typedef struct { int bone[4]; float part[4]; } Parts;       /* the bones from 1; 0 - no more of them */
typedef void (*SkinFn)(BYTE *leads);
static volatile SkinFn g_skin;
static __declspec(align(16)) __m128 g_bones[MOST_BONES + 1][4];
static int g_compare;

static __forceinline __m128 Three(const float *v) { return _mm_movelh_ps(_mm_castpd_ps(_mm_load_sd((const double *)v)), _mm_load_ss(v + 2)); }
static __forceinline void PutThree(float *to, __m128 v) { _mm_storel_pi((__m64 *)to, v); _mm_store_ss(to + 2, _mm_movehl_ps(v, v)); }

/* the pieces' corners first … last: places, normals, along the picture; come - how far each has come since (were - where it was) */
static void Move(const Parts *parts, const float *corners, const DWORD *corner_of, const float *normals, const DWORD *normal_of, const float *along, int n, float *places, float *out_normals, float *out_along, float *come, float *were)
{
    int i, k;
    for (i = 0; i < n; i++)
    {
        const Parts *p = &parts[corner_of[i]];
        const __m128 *b = g_bones[p->bone[0]];
        __m128 part = _mm_set1_ps(p->part[0]), a0 = _mm_mul_ps(b[0], part), a1 = _mm_mul_ps(b[1], part), a2 = _mm_mul_ps(b[2], part), a3 = _mm_mul_ps(b[3], part), v, r;
        for (k = 1; k < 4 && p->bone[k] > 0; k++)
        {
            b = g_bones[p->bone[k]];
            part = _mm_set1_ps(p->part[k]);
            a0 = _mm_add_ps(_mm_mul_ps(b[0], part), a0);
            a1 = _mm_add_ps(_mm_mul_ps(b[1], part), a1);
            a2 = _mm_add_ps(_mm_mul_ps(b[2], part), a2);
            a3 = _mm_add_ps(_mm_mul_ps(b[3], part), a3);
        }
        v = Three(corners + corner_of[i] * 3);
        r = _mm_add_ps(_mm_add_ps(_mm_mul_ps(_mm_shuffle_ps(v, v, 0x00), a0), _mm_mul_ps(_mm_shuffle_ps(v, v, 0x55), a1)), _mm_add_ps(_mm_mul_ps(_mm_shuffle_ps(v, v, 0xAA), a2), a3));
        PutThree(places + i * 3, r);
        if (come)
        {
            PutThree(come + i * 3, _mm_sub_ps(Three(were + i * 3), r));
            PutThree(were + i * 3, r);
        }
        if (out_normals)
        {
            __m128 sum, one;
            v = Three(normals + normal_of[i] * 3);
            r = _mm_add_ps(_mm_add_ps(_mm_mul_ps(_mm_shuffle_ps(v, v, 0x00), a0), _mm_mul_ps(_mm_shuffle_ps(v, v, 0x55), a1)), _mm_mul_ps(_mm_shuffle_ps(v, v, 0xAA), a2));
            v = _mm_mul_ps(r, r);
            /* (y * y) + (x * x + z * z), one over its root as the processor guesses it, nothing for nothing */
            sum = _mm_add_ss(_mm_shuffle_ps(v, v, 0x55), _mm_add_ss(v, _mm_movehl_ps(v, v)));
            one = _mm_andnot_ps(_mm_cmpeq_ss(sum, _mm_setzero_ps()), _mm_rsqrt_ss(sum));
            PutThree(out_normals + i * 3, _mm_mul_ps(r, _mm_shuffle_ps(one, one, 0x00)));
        }
        if (out_along)
        {
            v = Three(along + i * 4);
            r = _mm_add_ps(_mm_add_ps(_mm_mul_ps(_mm_shuffle_ps(v, v, 0x00), a0), _mm_mul_ps(_mm_shuffle_ps(v, v, 0x55), a1)), _mm_mul_ps(_mm_shuffle_ps(v, v, 0xAA), a2));
            PutThree(out_along + i * 4, r);
        }
    }
}

/* the same by the game's own functions, for the comparison */
static void MoveAsTheGame(const Parts *parts, const BYTE *turned, const float *corners, const DWORD *corner_of, const float *normals, const DWORD *normal_of, const float *along, int n, float *places, float *out_normals, float *out_along)
{
    int i, k;
    float m[12], v[3];
    for (i = 0; i < n; i++)
    {
        const Parts *p = &parts[corner_of[i]];
        for (k = 0; k < 12; k++)
            m[k] = ((const float *)(turned - 0x30 + (ptrdiff_t)p->bone[0] * 0x30))[k] * p->part[0];
        for (k = 1; k < 4 && p->bone[k] > 0; k++)
        {
            const float *b = (const float *)(turned - 0x30 + (ptrdiff_t)p->bone[k] * 0x30);
            int j;
            for (j = 0; j < 12; j++)
                m[j] = b[j] * p->part[k] + m[j];
        }
        ((void (*)(float *, const float *, const float *))GAME(0x18870))(places + i * 3, corners + corner_of[i] * 3, m);
        if (out_normals)
        {
            ((void (*)(float *, const float *, const float *))GAME(0x18910))(v, normals + normal_of[i] * 3, m);
            ((void (*)(float *, const float *))GAME(0x19840))(out_normals + i * 3, v);
        }
        if (out_along)
            ((void (*)(float *, const float *, const float *))GAME(0x18910))(out_along + i * 4, along + i * 4, m);
    }
}

static void Compare(const Parts *parts, const BYTE *turned, const float *corners, const DWORD *corner_of, const float *normals, const DWORD *normal_of, const float *along, int n)
{
    static int said;
    static LONG64 all;
    static float worst[3];
    float *a = (float *)calloc((SIZE_T)n * 20, 4), *b = a + (SIZE_T)n * 10;
    int i;
    if (!a)
        return;
    Move(parts, corners, corner_of, normals, normal_of, along, n, a, normals ? a + n * 3 : NULL, along ? a + n * 6 : NULL, NULL, NULL);
    MoveAsTheGame(parts, turned, corners, corner_of, normals, normal_of, along, n, b, normals ? b + n * 3 : NULL, along ? b + n * 6 : NULL);
    for (i = 0; i < n * 10; i++)
        worst[i < n * 3 ? 0 : i < n * 6 ? 1 : 2] = max(worst[i < n * 3 ? 0 : i < n * 6 ? 1 : 2], fabsf(a[i] - b[i]));
    all += n;
    if (said < 4 || (said & 1023) == 0)
        Log("skin compare corners=%lld, the farthest from the game's: place=%g cm normal=%g along=%g", all, worst[0], worst[1], worst[2]);
    said++;
    free(a);
}

static void Skin(BYTE *leads)
{
    BYTE *thing = PTRAT(leads, THING), *rows = PTRAT(thing, ROWS), *turned = PTRAT(leads, TURNED), *own;
    const Parts *parts = NULL;
    const float *normals = NULL;
    const DWORD *normal_of = NULL;
    int last = (int)U32AT(thing, ROWS_LAST), n = (int)U32AT(leads, BONES), i, k;
    while (!g_skin)
        Sleep(0);
    if (n > MOST_BONES || n < 0)
    {
        g_skin(leads);
        return;
    }
    if (U32AT(leads, WAITS))
        U32AT(leads, WAITS)--;
    ((void (*)(void *))GAME(0x6AB40))(NULL);
    for (i = 0; i <= last && !parts; i++)
        if ((U32AT(rows, i * 0x18 + 4) & 0xFFFF) == 0x1000)
            parts = (const Parts *)PTRAT(rows, i * 0x18 + 0x10);
    if (!parts)
        return;
    for (i = 0; i < n; i++)
    {
        BYTE *bone = PTRAT(PTRAT(leads, BONE_LIST), i * 8);
        float there[16];
        const float *m = (const float *)(turned + i * 0x30);
        if (!(U32AT(thing, 0xC) & 0x20))
        {
            ((void (*)(float *, BYTE *, BYTE *))GAME(0xD1B60))(there, thing + 0x40, bone);
            bone = (BYTE *)there;
        }
        ((void (*)(BYTE *, BYTE *, BYTE *))GAME(0x18B60))(turned + i * 0x30, PTRAT(leads, AT_REST) + i * 0x30, bone);
        for (k = 0; k < 4; k++)
            g_bones[i + 1][k] = _mm_set_ps(0, m[k * 3 + 2], m[k * 3 + 1], m[k * 3]);
    }
    for (i = 0; i <= last; i++)
        if ((U32AT(rows, i * 0x18 + 4) & 0xFFFF) == 2)
        {
            normals = (const float *)PTRAT(rows, i * 0x18 + 0x10);
            normal_of = (const DWORD *)PTRAT(PTRAT(thing, LISTS), (SIZE_T)U32AT(rows, i * 0x18 + 8) * 0x10 + 8);
        }
    own = PTRAT(leads, OWN);
    for (i = 0; i <= (int)U32AT(thing, PIECES_LAST); i++)
    {
        BYTE *piece = PTRAT(PTRAT(thing, PIECES), i * 8), *mine = own ? PTRAT(own, i * 8) : NULL, *to;
        DWORD has = U32AT(piece, HAS), first = U32AT(piece, FIRST);
        int count = (int)(U32AT(piece, LAST) - first) + 1;
        const DWORD *corner_of = (const DWORD *)PTRAT(PTRAT(thing, LISTS), 8) + first;
        int with_normals = (has & 2) && normals, with_along = PTRAT(piece, ALONG_AT_REST) && (has & 8);
        if (U32AT(piece, KIND) & 0x80000)
            continue;
        to = mine ? mine : ((BYTE * (*)(BYTE *, DWORD)) GAME(0x6B520))(piece, 0x88B9);
        if (to && count > 0)
        {
            if (g_compare)
                Compare(parts, turned, (const float *)PTRAT(leads, CORNERS), corner_of, with_normals ? normals : NULL, with_normals ? normal_of + first : NULL, with_along ? (const float *)PTRAT(piece, ALONG_AT_REST) : NULL, count);
            Move(parts, (const float *)PTRAT(leads, CORNERS), corner_of, normals, with_normals ? normal_of + first : NULL, (const float *)PTRAT(piece, ALONG_AT_REST), count, (float *)(to + (SIZE_T)PTRAT(piece, PLACES)),
                 with_normals ? (float *)(to + (SIZE_T)PTRAT(piece, NORMALS)) : NULL, with_along ? (float *)(to + (SIZE_T)PTRAT(piece, ALONG)) : NULL, has & 0x40 ? (float *)(to + (SIZE_T)PTRAT(piece, COME)) : NULL,
                 (float *)PTRAT(piece, WERE));
        }
        if (!mine)
            ((void (*)(BYTE *))GAME(0x6B560))(piece);
        else
        {
            (*(void(APIENTRY **)(GLenum, GLuint))GAME(0x498BB0))(0x8892, U32AT(piece, BUFFER));
            (*(void(APIENTRY **)(GLenum, ptrdiff_t, const void *, GLenum))GAME(0x498BF0))(0x8892, (ptrdiff_t)(int)U32AT(piece, 8) * (int)U32AT(piece, 0xC), mine, U32AT(GAME(0x2B4440), 0));
        }
    }
    U32AT(thing, CHANGED) = 1;
    ((void (*)(BYTE *, BYTE *))GAME(0x18200))(leads + TOLD, leads);
}

static const Site Places[] = {
    {"Skin", 0xD2A40, 32, "53 57 56 41 54 41 55 41 56 41 57 48 8D A4 24 D0 FE FF FF 48 89 8C 24 B8 00 00 00 48 89 C8 83 78"},
    {"BoneThere", 0xD1B60, 32, "53 57 56 48 8D 64 24 E0 48 89 CB 48 89 D6 4C 89 C7 49 89 F0 48 89 FA 48 89 D9 E8 81 6F F4 FF 49"},
};

void SkinStart(BYTE *image, const wchar_t *dir)
{
    wchar_t path[MAX_PATH];
    if (!PlacesRight(image, Places, sizeof Places / sizeof Places[0], "skin"))
        return;
    _snwprintf_s(path, MAX_PATH, _TRUNCATE, L"%s\\eck_skin.txt", dir);
    g_compare = GetFileAttributesW(path) != INVALID_FILE_ATTRIBUTES;
    g_skin = (SkinFn)Detour(0xD2A40, 7, (void *)Skin);
    if (!g_skin)
        Log("skin off reason=no-page");
}
