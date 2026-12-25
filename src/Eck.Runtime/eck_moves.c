/*
 * The moves of close combat (0.9.77, the user's points 76, 77): abilities of the project's that are learned in the game's window of skills (the key K, eck_skills.c) and begin where the game has
 * its own fighting — by a click among the plain blows, two quick clicks, Alt with the button, or by themselves when somebody strikes. What a move does stands in its blocks, as with every
 * ability (eck_abilities.c); how the body goes — in a clip (eck_motions.c). Here is only when.
 *
 * - The left button. The game reads the mouse in the middle of his step (0xAA080) and begins a blow by it (0xAE9D0): the two calls of his mind come here first (OnBlow, OnPeace of
 *   eck_abilities.c). Two clicks within three tenths of a second are the game's own «heavy blow»; with empty hands and a move for it known they are that move instead. The blow the first click
 *   has begun has hardly moved by then and gives way.
 * - The guard. His arms are held before him while a blow comes at him and he does nothing with them himself; the rest of him is the game's. A blow counts less then (+0x1298 of the one who is
 *   struck, for as long as the game counts it).
 * - A leg that flies at his head is told of a third of a second before (eck_motions.c, Warn): time enough to duck, if he has not begun a blow himself.
 * - On his belly A and D roll him over, to the side they are on the screen.
 *
 * The research: research/evidence/close_combat_report.md.
 */
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <math.h>
#include <stdlib.h>
#include <string.h>
#include "eck_game.h"
#include "eck_turns.h"
#include "eck_ability.h"
#include "eck_moves.h"
#include "eck_skills.h"

#define KEYS 0x49CDC0         /* the keys of the world that are held: 1, 2, 4, 8 — W, A, S, D; 0x10 — X (he crouches), 0x20 — Shift, 0x80 — Alt (the thrust) */
#define KEY_ALT 0x80
#define KEY_CROUCH 0x10
#define KEY_LEFT 2
#define KEY_RIGHT 8
#define BUTTONS 0x49CDD0      /* the buttons of the mouse held over the scene: 1 — left */
#define VIEW 0x4EFC90         /* the view of the scene: +0x1C0 its camera, whose first row (+0x40) looks to the right of the screen */
#define TWICE 300             /* the game's own time between two clicks that are one, milliseconds of the world */
#define WAITS 900             /* so long a move that was asked for waits till his hands are free */
#define HOLDS_ON 320          /* the hands stay up so long after the last look that saw a blow coming */
#define BLOW_OVER 0.72f       /* how far a blow of the game's is when it does no more harm (+0xA28) */

/* ------------------------------------------------------------------ whose move it is */

int MoveByItself(int by) { return by == BY_FALL || by == BY_HURT || by == BY_KICKED || by == BY_GUARD || by == BY_COUNTER || by == BY_PRONE; }

static int IsPlayer(BYTE *who) { return who == PTRAT(GAME(PLAYER), 0); }

/* he has it: the player has learned it and uses it, a creature has it on its bar */
static int Has(BYTE *who, const Ability *a)
{
    BYTE *record;
    int i;
    if (IsPlayer(who))
        return Knows(who, a->identity) && (!a->move || MoveOn(who, a->identity));
    record = PTRAT(who, 0x10A0);
    for (i = 0; record && i < 10; i++)
        if ((U32AT(record, 0x198 + i * 4) & 0xFFFF) == (a->identity & 0xFFFF))
            return 1;
    return 0;
}

/* his hands are as the move needs them, and he has the focus for it */
static int Able(BYTE *who, const Ability *a)
{
    return F32AT(who, 0xD74) >= a->cost && !(a->onehand && HandsFull(who)) && !(a->bare && !HandsBare(who));
}

/* the move of the player's that begins so now; of several (two for the double click) the one that was used longest ago */
static Ability *Pick(BYTE *who, int by, DWORD now)
{
    Ability *best = NULL;
    int i, n = AbilityCount(), armed = (U32AT(who, 0x1068) & 0x30) != 0;
    for (i = 0; i < n; i++)
    {
        Ability *a = AbilityAt(i);
        if (a->kind == KIND_PASSIVE || (a->by != by && !(by == BY_ALT_CLICK && a->by == BY_ALT_CLICK_UNARMED && !armed)) || (int)(a->ready - now) > 0 || !Has(who, a) || !Able(who, a))
            continue;
        if (!best || (int)(a->used - best->used) < 0)
            best = a;
    }
    return best;
}

/* ------------------------------------------------------------------ whose blow is coming at him */

/* how far aside from where he looks somebody is, radians */
static float Aside(BYTE *who, BYTE *other)
{
    return fabsf(Wrap(atan2f(F32AT(other, 0x2C4) - F32AT(who, 0x2C4), F32AT(other, 0x2CC) - F32AT(who, 0x2CC)) - atan2f(F32AT(who, 0xA48), F32AT(who, 0xA50))));
}

static BYTE *Striker(BYTE *who)
{
    BYTE *near_[24], *best = NULL;
    float score = 1e9f;
    int n = PeopleNear(who, 330, near_, 24), i;
    for (i = 0; i < n; i++)
    {
        BYTE *e = near_[i], *to = NULL;
        DWORD state = U32AT(e, 0xDF4);
        float x = F32AT(e, 0x2C4) - F32AT(who, 0x2C4), z = F32AT(e, 0x2CC) - F32AT(who, 0x2CC), d = sqrtf(x * x + z * z);
        int comes;
        if (d >= score || !Alive(e) || (state & 0xA00) || Aside(who, e) > 1.8f)
            continue;
        if (state == 2)
            /* a blow of the game's: he reaches so far with what he holds (+0x990), and he looks where he strikes */
            comes = F32AT(e, 0xA28) < BLOW_OVER && d < F32AT(e, 0x990) + 90 && Aside(e, who) < 0.8f && (PTRAT(e, 0xE38) == who || Hostile(e, who) || Hostile(who, e));
        else if (MotionStrikes(e, &to))
            comes = to == who;
        else
            comes = (NetPosture(e) & POSTURE_FILM) && d < 260 && Aside(e, who) < 0.9f;
        if (!comes)
            continue;
        best = e;
        score = d;
    }
    return best;
}

/* ------------------------------------------------------------------ the mouse */

static int g_ours;                     /* the button is held down for a move: the game gets nothing of it, however long */
static Ability *g_wish;                /* asked for, also while a blow of his goes on or he still walks: it begins when his hands are free, soon or not at all */
static DWORD g_wished, g_first;        /* when; when the first of two clicks came */
static DWORD g_began;                  /* when the last move was sent for */
static int g_cuts;                     /* it was the second of two clicks: what the first one has begun gives way */
static DWORD g_threatened;             /* when a blow was seen last that comes at the player */

static void Wish(Ability *a, DWORD now, int cuts)
{
    g_ours = 1;
    g_wish = a;
    g_wished = now;
    g_cuts = cuts;
}

/* a plain blow becomes a series now and then: not the first one always, never the fourth without it */
static int Mixes(BYTE *who, const Ability *a)
{
    static int plain;
    const Step *film = AbilityStep(a, OP_FILM);
    BYTE *foe = film ? FoeBefore(who, MotionReach(who, ID_OF(film)) + 80, 1.0f) : NULL;
    if (!foe || (U32AT(foe, 0xDF4) & 0xA00) || MotionRises(foe))
        return 0;
    if (rand() % 100 >= 30 + 35 * plain)
    {
        plain++;
        return 0;
    }
    plain = 0;
    return 1;
}

/* each step of the world, and again when the game's own mind has read the mouse: it reads it in the middle of the step */
int MovesPress(BYTE *who, DWORD now)
{
    static DWORD was, last;
    DWORD down = U32AT(GAME(BUTTONS), 0) & 1, keys = U32AT(GAME(KEYS), 0);
    int fresh = down && !was, twice;
    Ability *a = NULL;
    was = down;
    if (!down)
        g_ours = 0;
    if (!fresh)
        return g_ours;
    twice = last && now - last < TWICE;
    g_first = last;
    last = twice || (keys & KEY_ALT) ? 0 : now;
    if (!Alive(who) || (U32AT(who, 0xDF4) & 0xB00))
        return g_ours;
    if (keys & KEY_ALT)
    {
        if (keys & KEY_CROUCH)
            a = Pick(who, BY_ALT_X, now);
        if (!a)
            a = Pick(who, BY_ALT_CLICK, now);
    }
    else if (!who[0x12FE])
        ;                   /* (he is not in the fighting stance: a click takes things, two clicks begin a talk) */
    else if (twice)
    {
        if (now - g_threatened < 350 || Striker(who))
            a = Pick(who, BY_COUNTER, now);
        if (!a)
            a = Pick(who, BY_DOUBLE, now);
    }
    else if ((a = Pick(who, BY_BLOW, now)) != NULL && !Mixes(who, a))
        a = NULL;
    /* (else the button stays the game's: its own blow, its thrust, its heavy blow) */
    if (a)
        Wish(a, now, twice);
    return g_ours;
}

int MovesWanted(void)
{
    int i, n = AbilityCount();
    for (i = 0; i < n; i++)
    {
        int by = AbilityAt(i)->by;
        if (AbilityAt(i)->kind != KIND_PASSIVE && (by == BY_ALT_CLICK || by == BY_ALT_CLICK_UNARMED || by == BY_DOUBLE || by == BY_BLOW || by == BY_ALT_X || by == BY_COUNTER))
            return 1;
    }
    return 0;
}

/* what was asked for begins as soon as it can */
static void Wished(BYTE *who, DWORD now)
{
    DWORD state = U32AT(who, 0xDF4);
    if (!g_wish)
        return;
    if (now - g_wished > WAITS || !Alive(who) || (state & 0xA00))
    {
        g_wish = NULL;
        return;
    }
    if (g_cuts)
    {
        if (state == 2 && F32AT(who, 0xA28) < 0.5f && now - g_first < 700)
        {
            /* the blow of the first click goes back to how he stands in a fight, as when the game itself breaks one off (FUN_1000c1cf0) */
            ((void (*)(BYTE *, DWORD, DWORD, char))GAME(0x179EE0))(who, U32AT(who, 0xEB0), 10, 0);
            U32AT(who, 0x1208) = 1;
            U32AT(who, 0xDF4) = 0;
            g_cuts = 0;
        }
        else if (MotionGiveWay(who, 0.45f) || now - g_wished > 300)
            g_cuts = 0;
        else if (g_began && now - g_began < 120)
            return;             /* (a series the first click has asked for is on its way through the main thread: it begins, and gives way then) */
    }
    if (CanAct(who))
    {
        g_wish->used = now;
        g_began = now;
        AbilityBegin(who, g_wish, 0);
        g_wish = NULL;
    }
}

/* ------------------------------------------------------------------ his hands before him */

/* the guard he has now; NULL — none */
static const Ability *GuardOf(BYTE *who)
{
    int i, n = AbilityCount();
    for (i = 0; i < n; i++)
    {
        const Ability *a = AbilityAt(i);
        if (a->by == BY_GUARD && a->kind != KIND_PASSIVE && Has(who, a) && Able(who, a) && AbilityStep(a, OP_GUARD))
            return a;
    }
    return NULL;
}

static void Guarding(BYTE *who, int striking)
{
    const Ability *a = GuardOf(who);
    if (a && !striking && !(U32AT(who, 0xDF4) & 0xB22) && !MotionLed(who))
        MotionGuard(who, ID_OF(AbilityStep(a, OP_GUARD)), HOLDS_ON);
}

float MoveShields(BYTE *him, BYTE *by)
{
    float up = MotionGuarded(him), through;
    const Ability *a;
    const Step *s;
    if (up < 0.25f || Aside(him, by) > 1.75f || (a = GuardOf(him)) == NULL)
        return 1;
    s = AbilityStep(a, OP_GUARD);
    /* (c — of a fist and a leg, d — of a weapon: so many hundredths come through) */
    through = ((U32AT(by, 0x1068) & 0x30) && !MotionLed(by) ? s->d : s->c) * 0.01f;
    through = through < 0 ? 0 : min(through, 1);
    return 1 - (1 - through) * up;
}

void ShieldUp(BYTE *by, Shield *s)
{
    static BYTE *told;
    static DWORD when;
    BYTE *part;
    float through;
    s->him = NULL;
    if (U32AT(by, 0xC18) != 1 || !(part = PTRAT(by, 0xC20)))
        return;
    s->him = PTRAT(part, 0x420);
    if (!s->him || (U32AT(s->him, 0xC) & 0xFF000000) != 0x1A000000 || (through = MoveShields(s->him, by)) >= 1)
    {
        s->him = NULL;
        return;
    }
    s->was = F32AT(s->him, 0x1298);
    F32AT(s->him, 0x1298) = 1 - (1 - s->was) * through;
    /* (a blade that lies on him is met at every step: one line for a blow) */
    if (s->him != told || SIM_NOW() - when > 400)
        Log("guard: %.0f%% of a blow comes through to %u", through * 100, (DWORD)(ULONG_PTR)s->him);
    told = s->him;
    when = SIM_NOW();
    /* the next one may come at once: they stay up */
    MotionGuard(s->him, ID_OF(AbilityStep(GuardOf(s->him), OP_GUARD)), HOLDS_ON);
}

void ShieldDown(const Shield *s)
{
    if (s->him)
        F32AT(s->him, 0x1298) = s->was;
}

/* ------------------------------------------------------------------ under a leg */

void MoveWarned(BYTE *him, BYTE *by, const float *n)
{
    DWORD now = SIM_NOW(), state = U32AT(him, 0xDF4);
    int i, count = AbilityCount();
    if (!Alive(him) || (state & 0xB22) || MotionLed(him) || Aside(him, by) > 1.5f)
        return;
    for (i = 0; i < count; i++)
    {
        Ability *a = AbilityAt(i);
        if (a->by != BY_KICKED || a->kind == KIND_PASSIVE || !Has(him, a) || !Able(him, a))
            continue;
        /* one that goes low is not ducked under */
        if (n[1] > 0)
        {
            Log("move %X: a leg comes low", a->identity);
            return;
        }
        if (IsPlayer(him) ? (int)(a->ready - now) > 0 : !CreatureMay(him, a, now))
            continue;
        AbilityBegin(him, a, 0);
        return;
    }
}

/* ------------------------------------------------------------------ on his belly */

/* how much a way of the level, one long, goes to the right on the screen */
static float Rightward(const float way[3])
{
    BYTE *view = PTRAT(GAME(VIEW), 0), *camera = view ? PTRAT(view, 0x1C0) : NULL;
    const float *right = camera ? (const float *)(camera + 0x40) : NULL;
    return right ? way[0] * right[0] + way[1] * right[1] + way[2] * right[2] : 0;
}

static void Prone(BYTE *who, DWORD now)
{
    static DWORD asked;
    DWORD keys = U32AT(GAME(KEYS), 0) & (KEY_LEFT | KEY_RIGHT), state = U32AT(who, 0xDF4);
    Ability *a;
    float ahead[3], left[3], n, on;
    BYTE *head;
    int mirrored;
    if ((keys != KEY_LEFT && keys != KEY_RIGHT) || now - asked < 120 || (state & 0xA00) != 0x200 || !Alive(who) || MotionLed(who) || !MotionDown(who) || !MotionOnBelly(who) || (a = Pick(who, BY_PRONE, now)) == NULL)
        return;
    head = MotionPart(who, 9);
    if (!head)
        return;
    /* where his head lies from his hips; his left is a quarter turn from that, for one who looks at the floor */
    ahead[0] = F32AT(head, 0x2C4) - F32AT(who, 0x2C4);
    ahead[2] = F32AT(head, 0x2CC) - F32AT(who, 0x2CC);
    n = sqrtf(ahead[0] * ahead[0] + ahead[2] * ahead[2]);
    if (n < 5)
        return;
    left[0] = ahead[2] / n;
    left[1] = 0;
    left[2] = -ahead[0] / n;
    on = Rightward(left);
    /* A — to the left of the screen; when he lies across the look and neither side is left there, his own left */
    if (fabsf(on) < 0.2f)
        mirrored = keys == KEY_RIGHT;
    else
        mirrored = (on > 0) == (keys == KEY_LEFT);
    a->used = asked = now;
    AbilityBegin(who, a, mirrored ? KEY_MIRRORED : 0);
}

/* ------------------------------------------------------------------ every step of the world */

void MovesStep(BYTE *player, DWORD now)
{
    static DWORD looked;
    static BYTE *all[1000];
    int i, k, n, count;
    MovesPress(player, now);
    Wished(player, now);
    if (now - looked < 24)
        return;
    looked = now;
    Prone(player, now);
    if ((count = AbilityCount()) == 0)
        return;
    if (Alive(player) && Striker(player))
    {
        g_threatened = now;
        Guarding(player, (U32AT(GAME(BUTTONS), 0) & 1) != 0 || g_wish != NULL);
    }
    /* the creatures that have such a move: in the host's game */
    for (i = 0; i < count && !((AbilityAt(i)->by == BY_GUARD || AbilityAt(i)->by == BY_COUNTER) && AbilityAt(i)->creatures > 0); i++)
        ;
    if (i == count || NetGuest())
        return;
    n = People(SceneOf(player), all, 1000);
    for (k = 0; k < n; k++)
    {
        BYTE *who = all[k], *foe = PTRAT(who, 0xE38);
        if (who == player || NetPosture(who) || !foe || !Alive(who) || !PTRAT(who, 0xD40) || (U32AT(who, 0xDF4) & 0xB22) || MotionLed(who) || !HandsBare(who))
            continue;
        for (i = 0; i < count; i++)
            if ((AbilityAt(i)->by == BY_GUARD || AbilityAt(i)->by == BY_COUNTER) && Has(who, AbilityAt(i)))
                break;
        if (i == count || !Striker(who))
            continue;
        Guarding(who, 0);
        for (i = 0; i < count; i++)
        {
            Ability *a = AbilityAt(i);
            if (a->by == BY_COUNTER && a->creatures > 0 && Has(who, a) && Able(who, a) && CanAct(who) && CreatureMay(who, a, now))
            {
                AbilityBegin(who, a, 0);
                break;
            }
        }
    }
}

void MovesForget(void)
{
    int i, n = AbilityCount();
    g_wish = NULL;
    g_ours = 0;
    g_threatened = g_began = 0;
    for (i = 0; i < n; i++)
        AbilityAt(i)->used = 0;
}

/* ------------------------------------------------------------------ for the window of skills (eck_skills.h) */

/* the headings they stand under: what begins them */
enum { UNDER_BLOW = 1, UNDER_DOUBLE, UNDER_ALT, UNDER_ALT_X, UNDER_ITSELF, UNDER_PRONE, UNDER_BAR };

static int Under(const Ability *a)
{
    if (a->kind == KIND_PASSIVE)
        return UNDER_ITSELF;
    switch (a->by)
    {
    case BY_ALT_CLICK:
    case BY_ALT_CLICK_UNARMED: return UNDER_ALT;
    case BY_ALT_X: return UNDER_ALT_X;
    case BY_DOUBLE:
    case BY_COUNTER: return UNDER_DOUBLE;
    case BY_BLOW: return UNDER_BLOW;
    case BY_PRONE: return UNDER_PRONE;
    case BY_BAR: return UNDER_BAR;
    }
    return UNDER_ITSELF;
}

int SkillMoves(const SkillMove **list)
{
    static SkillMove moves[64];
    static int count = -1, russian;
    int i, k, n = AbilityCount();
    if (count < 0 || russian != WordsRussian())
    {
        russian = WordsRussian();
        count = 0;
        for (i = 0; i < n && count < 64; i++)
        {
            const Ability *a = AbilityAt(i);
            SkillMove m;
            if (!a->move)
                continue;
            memset(&m, 0, sizeof m);
            m.identity = a->identity;
            m.name = !russian && a->name_en ? a->name_en : a->name;
            m.about = !russian && a->about_en ? a->about_en : a->about;
            m.key = !russian && a->key_en ? a->key_en : a->key;
            m.start = Under(a);
            /* two kicks by one press would be one over the other: he chooses which (the user's point 76) */
            m.only = m.start == UNDER_ALT || m.start == UNDER_ALT_X;
            m.icon = a->move - 1;
            for (k = count++; k > 0 && moves[k - 1].start > m.start; k--)
                moves[k] = moves[k - 1];
            moves[k] = m;
        }
    }
    *list = moves;
    return count;
}

/* The entry of his record that says it (its second word): 0x1000 — he knows it; the low twelve bits — how much of it he has learned. No mark 0x2000 «he studies it»: the game has one such power at a
   time and takes the mark away when another is chosen in the tree; and none of 0x4000: with it the game takes it for a power that may be laid on the bar */
int MoveKnown(BYTE *who, DWORD identity, int *progress)
{
    BYTE *entry = Studied(who, identity);
    DWORD what = entry ? U32AT(entry, 4) : 0;
    if (progress)
        *progress = what & 0x1000 ? 4096 : (int)(what & 0xFFF);
    return !entry ? 0 : what & 0x1000 ? 2 : 1;
}

void MoveLearn(BYTE *who, DWORD identity, int progress) { Teach(who, identity, progress >= 4096 ? 0x1FFF : (DWORD)max(progress, 0)); }
