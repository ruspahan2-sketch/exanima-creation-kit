/* rotations for the parts of the module that lead bodies (eck_motions.c, eck_net.c): quaternions xyzw as usual, matrices of rows as the game's */
#pragma once
#include <math.h>
#include <string.h>

static __inline float Dot4(const float *a, const float *b) { return a[0] * b[0] + a[1] * b[1] + a[2] * b[2] + a[3] * b[3]; }

/* first b, then a */
static __inline void Mul(const float a[4], const float b[4], float out[4])
{
    float x = a[3] * b[0] + a[0] * b[3] + a[1] * b[2] - a[2] * b[1], y = a[3] * b[1] - a[0] * b[2] + a[1] * b[3] + a[2] * b[0];
    float z = a[3] * b[2] + a[0] * b[1] - a[1] * b[0] + a[2] * b[3], w = a[3] * b[3] - a[0] * b[0] - a[1] * b[1] - a[2] * b[2];
    out[0] = x;
    out[1] = y;
    out[2] = z;
    out[3] = w;
}

static __inline void Between(const float a[4], const float b[4], float t, float out[4])
{
    float d = Dot4(a, b), s = d < 0 ? -1.0f : 1.0f, ka = 1 - t, kb = t, n;
    int i;
    d *= s;
    if (d < 0.9995f)
    {
        float angle = acosf(d), k = 1 / sinf(angle);
        ka = sinf((1 - t) * angle) * k;
        kb = sinf(t * angle) * k;
    }
    for (i = 0; i < 4; i++)
        out[i] = a[i] * ka + b[i] * kb * s;
    n = sqrtf(Dot4(out, out));
    for (i = 0; i < 4; i++)
        out[i] /= n > 1e-6f ? n : 1;
}

static __inline void Rows(const float q[4], float m[9])
{
    float x = q[0], y = q[1], z = q[2], w = q[3];
    m[0] = 1 - 2 * (y * y + z * z);
    m[1] = 2 * (x * y + w * z);
    m[2] = 2 * (x * z - w * y);
    m[3] = 2 * (x * y - w * z);
    m[4] = 1 - 2 * (x * x + z * z);
    m[5] = 2 * (y * z + w * x);
    m[6] = 2 * (x * z + w * y);
    m[7] = 2 * (y * z - w * x);
    m[8] = 1 - 2 * (x * x + y * y);
}

static __inline void OfRows(const float m[9], float q[4])
{
    float t = m[0] + m[4] + m[8], s, n;
    int i;
    if (t > 0)
    {
        s = sqrtf(t + 1) * 2;
        q[0] = (m[5] - m[7]) / s;
        q[1] = (m[6] - m[2]) / s;
        q[2] = (m[1] - m[3]) / s;
        q[3] = s / 4;
    }
    else if (m[0] > m[4] && m[0] > m[8])
    {
        s = sqrtf(1 + m[0] - m[4] - m[8]) * 2;
        q[0] = s / 4;
        q[1] = (m[3] + m[1]) / s;
        q[2] = (m[6] + m[2]) / s;
        q[3] = (m[5] - m[7]) / s;
    }
    else if (m[4] > m[8])
    {
        s = sqrtf(1 + m[4] - m[0] - m[8]) * 2;
        q[0] = (m[3] + m[1]) / s;
        q[1] = s / 4;
        q[2] = (m[7] + m[5]) / s;
        q[3] = (m[6] - m[2]) / s;
    }
    else
    {
        s = sqrtf(1 + m[8] - m[0] - m[4]) * 2;
        q[0] = (m[6] + m[2]) / s;
        q[1] = (m[7] + m[5]) / s;
        q[2] = s / 4;
        q[3] = (m[1] - m[3]) / s;
    }
    n = sqrtf(Dot4(q, q));
    for (i = 0; i < 4; i++)
        q[i] /= n > 1e-6f ? n : 1;
}

static __inline void Turned(const float v[3], const float m[9], float out[3])
{
    float x = v[0] * m[0] + v[1] * m[3] + v[2] * m[6], y = v[0] * m[1] + v[1] * m[4] + v[2] * m[7], z = v[0] * m[2] + v[1] * m[5] + v[2] * m[8];
    out[0] = x;
    out[1] = y;
    out[2] = z;
}

static __inline float Smooth(float t) { return t <= 0 ? 0 : t >= 1 ? 1 : t * t * (3 - 2 * t); }

static __inline float Wrap(float a)
{
    while (a > 3.14159265f)
        a -= 6.28318531f;
    while (a < -3.14159265f)
        a += 6.28318531f;
    return a;
}
