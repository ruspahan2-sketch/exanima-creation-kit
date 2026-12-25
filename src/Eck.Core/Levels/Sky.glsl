// The sky over the open air and the sea far out (0.9.69, 0.9.78): overhead one colour, at the edge that of the haze; the sun or the moon, stars by night, clouds that go with the wind. It comes after Air.glsl.
// One text for the module in the game (eck_camera_sky.c, eck_deep.c) and for the free camera of the editor (Renderer.Air.cs).

float eckHash(vec3 p) { p = fract(p * 0.1031); p += dot(p, p.zyx + 31.32); return fract((p.x + p.y) * p.z); }
float eckNoise(vec2 p) {
    vec2 i = floor(p), f = fract(p);
    f = f * f * (3.0 - 2.0 * f);
    return mix(mix(eckHash(vec3(i, 1.0)), eckHash(vec3(i + vec2(1.0, 0.0), 1.0)), f.x), mix(eckHash(vec3(i + vec2(0.0, 1.0), 1.0)), eckHash(vec3(i + vec2(1.0, 1.0), 1.0)), f.x), f.y);
}

vec3 eckSky(vec3 d) {
    float side = dot(d, eckSun.xyz), night = eckLight.w, cloudy = eckAbove.w;
    vec3 edge = eckAir(d) * 1.12, col = mix(edge, eckAbove.rgb, 1.0 - exp(-clamp(d.y, 0.0, 1.0) * 3.5));
    vec3 at = d * 240.0, cell = floor(at), mid = fract(at) - 0.5;
    float star = step(0.9975, eckHash(cell)) * smoothstep(0.5, 0.1, length(mid)) * smoothstep(0.02, 0.3, d.y);
    col += vec3(0.55, 0.6, 0.7) * star * night * (1.0 - cloudy) * (0.4 + 0.6 * eckHash(cell + 7.0));
    float disk = mix(0.99985, 0.9995, night);
    float glow = pow(max(side, 0.0), 350.0) * 0.5 + pow(max(side, 0.0), 24.0) * 0.12;
    float clear = 1.0 - smoothstep(0.45, 1.0, cloudy);
    col += (eckLight.rgb + 0.6 * night) * (smoothstep(disk - 0.0004, disk, side) * clear + glow * (0.25 + 0.75 * clear)) * mix(1.0, 0.35, night);
    if (d.y > 0.01) {
        vec2 p = d.xz / (d.y + 0.12) * 1.6 + vec2(eckEnds.w * (0.004 + 0.02 * eckMore.x), 0.0);
        float c = eckNoise(p) * 0.55 + eckNoise(p * 2.3 + 4.0) * 0.28 + eckNoise(p * 5.1 + 9.0) * 0.17;
        float cover = smoothstep(1.0 - cloudy * 0.9, 1.25 - cloudy * 0.75, c + 0.12) * smoothstep(0.0, 0.18, d.y);
        vec3 lit = mix(edge, vec3(dot(eckLight.rgb, vec3(0.333)) * 0.16 + dot(eckAbove.rgb, vec3(0.333))), 0.6) * (1.05 - cloudy * 0.4);
        col = mix(col, lit, cover * 0.85);
    }
    return col;
}

// what a deep sea sends back out of itself
vec3 eckDeep() { return vec3(0.030, 0.135, 0.175) * (dot(eckAbove.rgb, vec3(0.333)) * 0.55 + dot(eckAway.rgb, vec3(0.333)) * 0.35 + dot(eckLight.rgb, vec3(0.333)) * 0.02); }

// The sea far out. Its waves are too small to be seen there: they lean to and fro, so it mirrors the sky some way over its edge, and not all of what it would mirror were it flat
vec3 eckSea(vec3 at, vec3 way) {
    vec2 p = at.xz * 0.0011;
    float swell = eckNoise(p + eckEnds.w * vec2(0.05, 0.03)) + 0.5 * eckNoise(p * vec2(2.3, 2.9) - eckEnds.w * 0.06) - 0.75, d = distance(at, eckEye.xyz);
    // (where a dot of the screen covers more than a swell nothing is left of it)
    swell *= 1.0 - smoothstep(90.0, 520.0, d * d / (max(eckEye.y - at.y, 60.0) * 1240.0));
    vec3 up = normalize(vec3(way.x, 0.24 + 0.22 * swell, way.z));
    float shows = 0.03 + 0.44 * pow(clamp(1.0 + way.y, 0.0, 1.0), 3.4) * (1.0 + 0.35 * swell);
    vec3 sea = mix(eckDeep(), mix(eckAir(up), eckSky(up), eckSkyLeft(up)), shows), mirror = normalize(vec3(way.x, -way.y + 0.05 + 0.05 * swell, way.z));
    return sea + eckLight.rgb * pow(max(dot(mirror, eckSun.xyz), 0.0), 60.0) * 0.05 * (1.0 - 0.8 * eckAbove.w);
}

// all there is behind the last thing that stands: the sky, and under its edge the sea if there is one
vec3 eckBehindAll(vec3 way) {
    vec3 col = eckAir(way);
    if (way.y > 0.0)
        return mix(col, eckSky(way), eckSkyLeft(way));
    if (eckSun.w > -1e8) {
        // the sea, from where its sheets end to the edge of the earth
        vec3 at = eckEye.xyz + way * ((eckEye.y - eckSun.w) / max(-way.y, 1e-5));
        float left = eckLeft(at);
        if (left > 0.004)
            col = mix(col, eckSea(at, way), left);
        // Down there is the ground of the level itself: it cannot be seen but through a hole, a grating low in the wall of a house. No sea lies in it, but the dark (farther off a gap in the ground is better the haze)
        if (abs(at.x) < eckMore.z && abs(at.z) < eckMore.w)
            col *= smoothstep(4000.0, 9000.0, distance(at, eckEye.xyz));
    }
    return col;
}
