// One sees into the water (0.9.78, the user's point 80). When a sheet of water is drawn, all that is solid stands there already: the picture so far and its depth are copied, and every dot of the water knows
// what lies behind it and how far under the surface. It comes after Air.glsl and Sky.glsl. One text for the module in the game (eck_deep.c puts it into the game's shader of the sheets) and for the editor (Renderer.Water.cs).
//
// Whoever takes it in gives these:
//   eckDeepTex, eckBackTex   the depth and the picture of all that is solid
//   eckAt[4], eckLens[4]     for each of the pictures side by side its place (x, y, width, height) and what turns a dot of it into a direction
//   eckAxes[3]               the camera's axes: to the right, up, back
//   eckZ                     how a depth becomes a way ahead (x, y); z — 1: all this is on
//   eckFrom                  a word (#define) for the place it is seen from: there may be no open air, and no eckEye then

float eckAhead(float z) { return eckZ.y / min(z * 2.0 - 1.0 + eckZ.x, -1e-7); }

vec3 eckWay(vec2 dot_, int p) {
    vec2 on = (dot_ - eckAt[p].xy) / eckAt[p].zw * 2.0 - 1.0;
    return eckAxes[0].xyz * ((on.x + eckLens[p].z) * eckLens[p].x) + eckAxes[1].xyz * ((on.y + eckLens[p].w) * eckLens[p].y) - eckAxes[2].xyz;
}

// how rough it is: a mirror broken by ripples; where they are smaller than a dot of the screen they spread the light all the same (Water.glsl)
float eckRough(vec3 at, float foam) {
    float away = distance(at, eckFrom), foot = away * 0.0014 * max(1.0, away / max(eckFrom.y - at.y, 20.0) / 8.0);
    return mix(mix(0.052, 0.62, smoothstep(0.0, 0.6, clamp(log2(max(foot, 1.0) / 4.0) / 3.4, 0.0, 1.0))), 0.68, foam);
}

// The surface from below, the eye in the water: more or less straight up one sees out of it, bent and swaying, farther aside it throws back what is under it
vec3 eckUnder(vec3 at, vec3 n, vec3 way, float foam) {
    n = n.y < 0.0 ? -n : n;
    vec3 out_ = refract(way, -n, 1.333), back = reflect(way, -n), seen = eckAir(vec3(back.x, -abs(back.y), back.z));
    if (dot(out_, out_) > 0.25) {
        // (what stands over the water has its haze already; where nothing does there is the sky)
        ivec2 to = ivec2(gl_FragCoord.xy);
        vec3 over = texelFetch(eckDeepTex, to, 0).r < 0.99999 ? texelFetch(eckBackTex, to, 0).rgb : eckSky(out_);
        seen = mix(seen, over * eckDim(at), 0.98 - 0.98 * pow(1.0 - clamp(out_.y, 0.0, 1.0), 5.0));
    }
    return mix(eckAir(way), mix(seen, eckAir(vec3(0.0, 1.0, 0.0)) * 1.5, foam * 0.7), eckLeft(at));
}

// raw: foam, the light that plays on the bottom, damp sand, whether there is water; more: how deep it is (the root of it / 400 cm), 1 — a sea, 0 — a pool; light: all that falls on it; shine: the lamps and the sun
// in it; room: what is mirrored where there is no sky; p — which of the pictures
vec4 eckWater(vec3 at, vec3 n, vec4 raw, vec2 more, vec3 light, vec3 shine, vec3 room, int p) {
    vec3 toIt = at - eckFrom, way = normalize(toIt);
    float away = length(toIt), ahead = 1.0 / gl_FragCoord.w, deep = more.x * more.x * 400.0, wild = more.y, foam = smoothstep(0.10, 1.05, raw.r) * 0.92, there = raw.a;
    // (far off a dot of the screen covers land and sea of the painted pictures at once: there it is either the one or the other, and the damp sand is none of its business. From high above that is farther off)
    float high_ = max(1.0, (eckFrom.y - at.y) / 3000.0), coarse = smoothstep(2500.0 * high_, 8000.0 * high_, away), damp = raw.b * (1.0 - coarse);
    there = mix(there, smoothstep(0.35, 0.65, there), coarse);
    vec3 behind = texelFetch(eckBackTex, ivec2(gl_FragCoord.xy), 0).rgb;
    if (eckEye.w > 1.5 && toIt.y > 0.0)
        return vec4(mix(behind, eckUnder(at, n, way, foam), there), 1.0);
    if (there < 0.004)
        return vec4(behind * (1.0 - damp), 1.0);
    // what lies there, straight behind; then where the ray goes that the waves have bent
    float z = eckAhead(texelFetch(eckDeepTex, ivec2(gl_FragCoord.xy), 0).r);
    vec3 under = eckFrom + toIt * (z / ahead);
    vec2 lean = -n.xz / max(n.y, 0.3) * (0.32 * clamp(at.y - under.y, 0.0, 170.0));
    vec3 aside = vec3(lean.x, 0.0, lean.y);
    vec2 to = gl_FragCoord.xy + vec2(dot(eckAxes[0].xyz, aside), dot(eckAxes[1].xyz, aside)) / max(z, ahead) * 0.5 * eckAt[p].zw / eckLens[p].xy;
    to = clamp(to, eckAt[p].xy + 1.0, eckAt[p].xy + eckAt[p].zw - 1.0);
    vec3 bent = eckFrom + eckWay(to, p) * eckAhead(texelFetch(eckDeepTex, ivec2(to), 0).r), back = behind;
    if (bent.y < at.y - 0.5) {
        under = bent;
        back = textureLod(eckBackTex, to / vec2(textureSize(eckBackTex, 0)), 0.0).rgb;
    }
    // so much water lies over it (the sheet of a sea stands somewhat over its calm water: at the edge the painted depth has the say), and so far the light goes in it, down and up again: red goes first, then green,
    // blue last — sand is white at the edge, turquoise at a man's waist, blue farther out
    float high = min(max(at.y - under.y, 0.0), deep + 17.0 * smoothstep(0.0, 60.0, deep)), c = abs(way.y), path = high * (1.0 / sqrt(1.0 - (1.0 - c * c) * 0.565) + 0.85);
    vec3 left = exp(-path * mix(vec3(0.0135, 0.0070, 0.0100), vec3(0.0130, 0.0045, 0.0036), wild));
    vec3 body = mix(vec3(0.020, 0.030, 0.021), vec3(0.006, 0.036, 0.047), wild) * light * (1.0 - exp(-path * mix(0.0060, 0.0042, wild)));
    float shows = 0.02 + 0.98 * pow(1.0 - clamp(-dot(way, n), 0.0, 1.0), 5.0);
    shows *= mix(1.0, 0.62, smoothstep(600.0, 5000.0, away));
    vec3 over = room;
    if (eckMore.y > 0.5) {
        vec3 up = reflect(way, n);
        up = normalize(vec3(up.x, max(abs(up.y), 0.02 + 0.10 * smoothstep(600.0, 5000.0, away)), up.z));
        over = mix(eckAir(up), eckSky(up), eckSkyLeft(up));
    }
    // (the glade of the sun is held: a wide one of full strength blinds.) Bubbles: thick in the middle of it, thin at its edges, with holes
    float thick = eckNoise(at.xz * 0.085) * 0.6 + eckNoise(at.xz * 0.27 + 7.0) * 0.4;
    foam *= mix(1.0, 0.45 + 0.75 * thick, 0.8);
    vec3 white = vec3(0.50, 0.535, 0.545) * (0.78 + 0.44 * thick) * light / (1.0 + 0.9 * dot(light, vec3(0.333)));
    vec3 through = left * (0.84 + 1.5 * raw.g) * (1.0 - shows) * (1.0 - foam), own = mix(body * (1.0 - shows) + over * shows + shine / (1.0 + 1.3 * dot(shine, vec3(0.333))), white, foam);
    // (what is seen through it has the haze of its place already.) Far out it goes over into the sea of the sky's shader: no edge between the two
    if (eckEye.w > 0.5) {
        float far_ = wild * smoothstep(4200.0 * high_, 8800.0 * high_, away), t = eckLeft(at);
        if (far_ > 0.0) {
            own = mix(own, eckSea(at, way), far_);
            through *= 1.0 - far_;
        }
        own = own * t + eckAir(way) * (1.0 - t) * clamp(1.0 - through, 0.0, 1.0);
    }
    return vec4(mix(behind * (1.0 - damp), back * through + own, there), 1.0);
}
