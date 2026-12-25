// The water of the kit (0.9.72, the user's point 58): how it looks at a place of the level at a moment. One text for the view of the editor (it asks for every pixel) and for the module in the game
// (it paints with this the pictures the game's own shader lays on the sheets of water: src/Eck.Runtime/eck_water.c). GLSL 1.50 and ES 3.00; all lengths are centimetres, the level's X and Z.
//
// Whoever takes it in gives these:
//   uWtrMap    r — how deep the ground lies under the calm water (below 0: over it), g — how far the shore is (below 0: on land),
//              b — how strong the waves are: 0 a pool … 1 the open sea, a — how far something is that stands in the water
//   uWtrAt     the corner of that map (X, Z) and 1 / its size
//   uWtrRip    ripples: r — their height, b — the foam of splashes; uWtrRipAt — the middle of their window (X, Z), its size (0 — there are none)
//   uWtrSmall  the small waves of WaterWaves.glsl, WTR_SMALL cm of them: rg — how a sea leans by them along X and Z, ba — a pool; uWtrSwell  the long waves of a sea, WTR_WIDE cm of them: rg
//   uWtrTime   seconds
//   uWtrLight  how strong the light of the sun is, 0 … 1 a clear noon: white foam would burn out in it
//   uWtrEye    where it is seen from: X, how high over the water, Z; w — how much of the sky it shows to who looks along it (0 — whoever draws it knows the sky itself)
//   WTR_FOOT   how many centimetres of the water lie in one dot of what is seen at a place (0 — less than any wave)

struct Water
{
    vec3 colour;    // linear, as much of it as there is water (premultiplied)
    float covers;   // how much it hides what lies under it
    vec2 slope;     // how its surface leans along X and Z
    float gloss;
    float foam;
    // the same before it has a colour (WTR_RAW), for whoever sees what lies under it: the light that plays on the bottom, how dark the wet sand is, whether there is water, how deep, 1 — a sea
    float play, damp, there, deep, wild;
};

const float WTR_LONG = 640.0;       // from crest to crest of the waves that go to the shore
const float WTR_PERIOD = 5.2;       // seconds between them
const float WTR_RUN = 13.0;         // how high they run up the beach
const float WTR_SMALL = 640.0;      // how much of the water the pictures of its waves cover (WaterWaves.cs)
const float WTR_WIDE = 3200.0;

float wtrHash(vec2 p)
{
    uvec2 q = uvec2(ivec2(p)) * uvec2(1597334673u, 3812015801u);
    uint n = (q.x ^ q.y) * 1597334673u;
    n ^= n >> 15u;
    n *= 2246822519u;
    n ^= n >> 13u;
    return float(n & 0xFFFFFFu) / 16777215.0;
}

vec2 wtrHash2(vec2 p)
{
    return vec2(wtrHash(p), wtrHash(p + vec2(137.0, 311.0)));
}

// 0 … 1
float wtrNoise(vec2 x)
{
    vec2 p = floor(x), w = fract(x);
    w = w * w * (3.0 - 2.0 * w);
    return mix(mix(wtrHash(p), wtrHash(p + vec2(1.0, 0.0)), w.x), mix(wtrHash(p + vec2(0.0, 1.0)), wtrHash(p + vec2(1.0, 1.0)), w.x), w.y);
}

vec4 wtrMap(vec2 at)
{
    // (past the edge of the map a sea goes on: the shore is as much farther)
    vec2 on = (at - uWtrAt.xy) * uWtrAt.zw, past = max(max(-on, on - 1.0), 0.0) / uWtrAt.zw;
    vec4 m = texture(uWtrMap, on);
    float more = past.x + past.y;
    return vec4(m.r, m.g + (m.g > 0.0 ? more : -more), m.b, m.a + more);
}

// the train of the waves that go to the shore: the whole part — which of them, the rest — how far behind its crest a place is, 0 … 1. It is not the same everywhere along the shore
float wtrTrain(vec2 at, float shore)
{
    // (it bends less than the shore draws it, or a crest would lie over a whole bay at once)
    float bend = wtrNoise(at * 0.0010 + 7.3) * 0.62 + wtrNoise(at * 0.0043 + 3.1) * 0.10 + wtrNoise(at * 0.0131 + 1.7) * 0.034 + wtrNoise(at * 0.038 + uWtrTime * 0.23) * 0.010;
    return shore / WTR_LONG + uWtrTime / WTR_PERIOD + bend;
}

// how strong the n-th wave is here: no two are the same, and none is along its whole length
float wtrMood(float n, vec2 at)
{
    return 0.42 + 0.35 * wtrHash(vec2(n, 5.0)) + 0.62 * wtrNoise(at * 0.0024 + n * 17.0);
}

// How the wind leans the water (X, Z). Two pieces of the picture of its small waves lie one over another, one of them turned and larger, so that nobody sees it come again; at sea long waves go under them.
// Between the gusts there are smoother places. foot — how many centimetres a dot covers: the smaller copies of the picture show less and less of it
vec2 wtrWind(vec2 at, float wild, float foot)
{
    const mat2 turn = mat2(0.788, 0.616, -0.616, 0.788);
    float copy = log2(max(foot * 256.0 / WTR_SMALL, 1.0));
    vec4 a = textureLod(uWtrSmall, at / WTR_SMALL, copy), b = textureLod(uWtrSmall, turn * at / (WTR_SMALL * 1.37) + 0.31, max(copy - 0.45, 0.0));
    vec2 pool = a.ba + b.ba * turn, sea = a.rg + b.rg * turn;
    float gust = wtrNoise(at * 0.0047 + vec2(uWtrTime * 0.045, 3.0)) * 0.7 + wtrNoise(at * 0.013 - uWtrTime * 0.06) * 0.3;
    vec2 lean = mix(pool * 0.031, sea * 0.056, wild) * mix(0.55, 1.25, smoothstep(0.22, 0.78, gust));
    if (wild > 0.02)
        lean += textureLod(uWtrSwell, at / WTR_WIDE, log2(max(foot * 256.0 / WTR_WIDE, 1.0))).rg * 0.070 * wild;
    return lean;
}

float wtrRip(vec2 at)
{
    vec2 off = abs(at - uWtrRipAt.xy) / max(uWtrRipAt.z, 1.0);
    return uWtrRipAt.z > 0.0 && max(off.x, off.y) < 0.49 ? texture(uWtrRip, fract(at / uWtrRipAt.z)).r : 0.0;
}

// the surface over the calm water; under it the ground leans the waves to the shore
float wtrHeight(vec2 at)
{
    vec4 m = wtrMap(at);
    float h = wtrRip(at);
    if (m.b > 0.02)
    {
        // steep before the crest, long behind it
        float train = wtrTrain(at, m.g), n = floor(train), behind = train - n;
        h += (exp(-behind * 4.2) * wtrMood(n, at) + exp(-(1.0 - behind) * 14.0) * wtrMood(n + 1.0, at)) * 13.0 * m.b * smoothstep(3200.0, 900.0, m.g) * smoothstep(-20.0, 260.0, m.g);
    }
    return h;
}

// threads of foam: 1 on them, 0 between
float wtrThreads(vec2 p)
{
    vec2 cell = floor(p), in_ = fract(p);
    float one = 8.0, two = 8.0;
    for (int j = -1; j <= 1; j++)
        for (int i = -1; i <= 1; i++)
        {
            vec2 g = vec2(float(i), float(j)), o = wtrHash2(cell + g);
            o = 0.5 + 0.42 * sin(uWtrTime * 0.55 + 6.2831853 * o);
            float d = length(g + o - in_);
            if (d < one)
            {
                two = one;
                one = d;
            }
            else
                two = min(two, d);
        }
    return 1.0 - smoothstep(0.0, 0.5, two - one);
}

// foam so thick (0 … 1): what is left of it lies in threads
float wtrFoam(vec2 at, float thick)
{
    if (thick <= 0.01)
        return 0.0;
    vec2 p = at + vec2(wtrNoise(at * 0.021 + uWtrTime * 0.08), wtrNoise(at * 0.021 + 9.0 - uWtrTime * 0.07)) * 34.0;
    float fine = wtrNoise(at / 5.5), lace = max(wtrThreads(p / 41.0), wtrThreads(p / 16.0 + 3.7) * 0.8) * 0.66 + fine * 0.34;
    float need = 1.0 - clamp(thick * (0.55 + 0.9 * wtrNoise(at * 0.016 + 5.0)), 0.0, 1.0);
    return smoothstep(need, need + 0.42, lace + 0.1) * smoothstep(0.0, 0.15, thick) * (0.72 + 0.28 * fine);
}

Water wtrAt(vec2 at)
{
    vec4 m = wtrMap(at);
    float wild = m.b, up = 0.0, thick = 0.0, wet = 0.0, crest = 0.0, back = 1.0;
    if (wild > 0.02 && m.g < 3300.0)
    {
        // it comes to the shore, breaks, and what is left of it runs up the beach and back
        float train = wtrTrain(at, m.g), n = floor(train), behind = train - n, mood = mix(wtrMood(n, at), wtrMood(n + 1.0, at), smoothstep(0.75, 1.0, behind));
        float land = wtrTrain(at, 0.0), since = fract(land), last = wtrMood(floor(land), at);
        up = (since < 0.24 ? sin(since / 0.24 * 1.5707963) : 0.5 + 0.5 * cos((since - 0.24) / 0.76 * 3.1415927)) * WTR_RUN * last * wild - 3.0 * wild;
        float breaks = (260.0 + 260.0 * wtrNoise(at * 0.0033 + 2.0)) * mood, broken = smoothstep(breaks + 70.0, breaks - 50.0, m.g) * smoothstep(-30.0, 25.0, m.g + 40.0);
        crest = exp(-behind * 11.0) + exp(-(1.0 - behind) * 30.0);
        thick = broken * (crest * 1.05 + 0.62 * pow(1.0 - behind, 2.4)) * wild;
        // far out only a crest here and there is white
        thick += crest * smoothstep(0.80, 1.05, mood * (0.62 + 0.5 * wtrNoise(at * 0.0075 + n))) * smoothstep(2600.0, 700.0, m.g) * 0.8 * wild;
        wet = smoothstep(-WTR_RUN * 1.15, -2.0, m.r) * wild;
        back = since;
    }
    float wobble = (wtrNoise(at * 0.035 + uWtrTime * 0.11) - 0.5) + 0.5 * (wtrNoise(at * 0.09 - uWtrTime * 0.17) - 0.5);
    // how deep it is here now
    float deep = m.r + up + wobble * mix(0.8, 2.2, wild);
    float there = smoothstep(0.0, mix(0.8, 1.6, wild), deep);
    if (wild > 0.02)
        // the edge of the thin water on the sand: white while it runs up, threads of it left on the way back
        thick = max(thick, smoothstep(5.5, 0.6, deep) * smoothstep(60.0, -10.0, m.g - 60.0) * mix(1.0, 0.42, smoothstep(0.1, 0.55, back)) * wild + 0.33 * wild * (1.0 - back) * smoothstep(140.0, 20.0, m.g));
    // a pool: a narrow edge of foam that the water rocks
    float edge = m.g + wobble * 13.0;
    float rim = wtrNoise(at * 0.03 + uWtrTime * 0.06);
    thick = max(thick, (1.0 - wild) * (0.52 * smoothstep(8.0, 0.5, edge) * (0.45 + 0.55 * smoothstep(0.16, 0.62, wtrNoise(at * 0.011 + 21.0))) + 0.30 * smoothstep(30.0, 3.0, edge) * rim * rim));
    wet = max(wet, (1.0 - wild) * smoothstep(-5.0, -0.5, m.r));
    // round what stands in the water
    thick = max(thick, smoothstep(mix(9.0, 34.0, wild), 1.0, m.a + wobble * 9.0) * mix(0.72, 0.95, wild));
    if (uWtrRipAt.z > 0.0)
    {
        vec2 off = abs(at - uWtrRipAt.xy) / uWtrRipAt.z;
        if (max(off.x, off.y) < 0.49)
        {
            // (a high ripple is white along its top too)
            vec4 rip = texture(uWtrRip, fract(at / uWtrRipAt.z));
            thick = max(thick, max(min(rip.b * 1.7, 1.0), 0.42 * smoothstep(1.6, 7.0, rip.r)));
        }
    }
    float foam = wtrFoam(at, thick) * there;

    const float near = 3.0;
    float here = wtrHeight(at);
    vec2 lean = vec2(wtrHeight(at + vec2(near, 0.0)) - here, wtrHeight(at + vec2(0.0, near)) - here) / near;
    float foot = WTR_FOOT(at), lost = clamp(log2(max(foot, 1.0) / 4.0) / 3.4, 0.0, 1.0);
    if (uWtrRipAt.z > 0.0)
        // (the rings round whoever moves there are long and low: they are drawn steeper than they are, or the wind's ripples would hide them)
        lean += vec2(wtrRip(at + vec2(7.0, 0.0)) - wtrRip(at - vec2(7.0, 0.0)), wtrRip(at + vec2(0.0, 7.0)) - wtrRip(at - vec2(0.0, 7.0))) * (3.2 / 14.0);
    vec2 wind = wtrWind(at, wild, foot);
    // On a shallow bottom the light plays: it gathers under the crests of these same waves and thins out under their hollows — by how much closer to one another the rays come that fall through them
    float play = 0.0;
    if (deep > 1.0 && deep < 150.0 && lost < 0.9)
    {
        const float step_ = 5.0;
        vec2 gx = (wtrWind(at + vec2(step_, 0.0), wild, foot) - wind) / step_, gz = (wtrWind(at + vec2(0.0, step_), wild, foot) - wind) / step_;
        float far = min(deep, 55.0) * mix(2.0, 1.7, wild), rays = (1.0 + far * gx.x) * (1.0 + far * gz.y) - far * far * gx.y * gz.x;
        // (past the place where they meet they go apart again)
        play = clamp((1.0 / (max(rays, -0.4 * rays) + 0.19) - 0.95) / 4.2, 0.0, 1.0) * there * smoothstep(150.0, 20.0, deep) * smoothstep(1.0, 14.0, deep) * mix(0.8, 1.15, wild) * (1.0 - lost);
    }
    lean += wind * smoothstep(0.0, mix(7.0, 16.0, wild), deep) * (1.0 - 0.75 * foam);

    // the deeper, the darker and the less one sees through; what leans towards one looks deeper into it
    float clear = mix(38.0, 62.0, wild), dark = 1.0 - exp(-max(deep, 0.0) / clear), side = clamp(dot(lean, vec2(0.72, -0.69)) * mix(3.4, 2.2, wild), mix(-0.62, -0.42, wild), 1.2);
    vec3 thin = mix(vec3(0.050, 0.068, 0.040), vec3(0.045, 0.150, 0.140), wild), full = mix(vec3(0.0100, 0.0200, 0.0165), vec3(0.0030, 0.0270, 0.0390), wild);
    vec3 body = mix(thin, full, dark * dark) * (1.0 + side) + vec3(0.010, 0.050, 0.044) * clamp(crest, 0.0, 1.0) * wild * smoothstep(1800.0, 300.0, m.g);
    float covers = there * mix(mix(0.24, 0.14, wild), mix(0.95, 0.965, wild), dark);
    // a clear noon burns pale sand out to white (the game cuts off what is brighter than its picture can hold before the water is laid over it): the water takes more of it away then.
    // Who looks along the water does not see the bottom of the deep: there the game may have drawn none (it draws the ground of 64 cells at most)
    covers = max(covers, there * wild * smoothstep(140.0, 360.0, deep));
    covers = max(covers, there * max(0.76 * wild * smoothstep(0.60, 0.95, uWtrLight) * smoothstep(1.0, 32.0, deep), uWtrEye.w * smoothstep(40.0, 95.0, deep)));
    Water w;
    float white = foam * 0.92;
    w.covers = covers + white - covers * white;
    float dim = min(1.0, 0.66 / (0.6 + 2.9 * uWtrLight));
    w.colour = (body * mix(1.0, 0.72, uWtrLight) * covers + vec3(0.115, 0.110, 0.080) * play * dim) * (1.0 - white) + vec3(0.47, 0.50, 0.49) * white * dim;
    if (uWtrEye.w > 0.0)
    {
        // along the water one sees the sky in it, from above its depth
        vec3 way = normalize(vec3(uWtrEye.x - at.x, max(uWtrEye.y, 5.0), uWtrEye.z - at.y)), up = normalize(vec3(-lean.x, 1.0, -lean.y));
        float sky = 0.02 + 0.98 * pow(1.0 - clamp(dot(way, up), 0.0, 1.0), 5.0);
        w.colour = mix(w.colour, vec3(0.200, 0.245, 0.290) * mix(1.0, 0.45, uWtrLight) * w.covers, min(sky, 0.62) * there * uWtrEye.w * (1.0 - white));
    }
    // sand the last wave has left is dark and shines
    float damp = wet * (1.0 - there) * 0.42;
    w.covers = max(w.covers, damp);
    w.slope = clamp(lean, -0.7, 0.7) * there;
    // The sun in it: a mirror broken by the ripples into sparks, so the smoother the water itself, the smaller they are (the spot that is as bright as can be grows with the fourth root of the
    // roughness's fourth power). Where the ripples are too small to be seen they spread the light all the same: there it is dull
    float dull = mix(0.052, 0.74, smoothstep(0.0, 0.6, lost));
    w.gloss = mix(mix(0.68, 1.0 - dull, there), 0.32, foam) * smoothstep(0.0, 0.02, w.covers);
    w.foam = foam;
    w.play = play;
    w.damp = damp;
    w.there = there;
    w.deep = max(deep, 0.0);
    w.wild = wild;
    return w;
}
