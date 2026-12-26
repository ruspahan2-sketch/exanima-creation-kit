// The haze of the open air in the views that look along the ground (0.9.78, the user's point 78): what a thing at some place sends is left by exp(-(as much haze as lies on the way)), the rest is the colour the
// haze has that way — lighter round the sun. It lies on the ground and thins out upwards. One text for the module in the game (eck_air.c puts it into the game's own shaders) and for the free camera of the editor
// (Renderer.Air.cs). GLSL 1.50 and ES 3.00, colours linear, lengths centimetres.
//
// Whoever takes it in gives these numbers (vec4 each):
//   eckEye      where it is seen from; w — 1: the haze is on; 2: the eye is in the water, and the haze is the water itself
//   eckSun      the way to the sun or the moon; w — how high the sea stands (below -1e8: there is none)
//   eckAway     the colour of the haze away from the sun; w — how thick it is
//   eckTowards  the same towards it; w — 1 / the height in which it thins out by e
//   eckShine    what the haze round the sun shines with; w — the height it lies on (in the water: how high its sheet lies)
//   eckEnds     so near there is none; from where to where the last of a thing goes; w — a clock, seconds
//   eckLight    the light of the sun or the moon; w — 1: it is night
//   eckAbove    the colour overhead; w — clouds, 0…1
//   eckMore     x — wind, y — 1: there is a sky at all; zw — the level has ground of its own, or water over it, so far from its middle, across and behind (less a cell; 0 — it has none)

vec3 eckAir(vec3 way) {
    // (in the water it is lighter upwards, wherever the sun stands)
    float side = eckEye.w > 1.5 ? way.y : dot(way, eckSun.xyz);
    return mix(eckAway.rgb, eckTowards.rgb, side * 0.5 + 0.5) + eckShine.rgb * pow(max(side, 0.0), 10.0);
}

// what is left of a thing at a place
float eckLeft(vec3 at) {
    float d = distance(at, eckEye.xyz), c = (at.y - eckEye.y) * eckTowards.w;
    float mean = exp(-max((eckEye.y - eckShine.w) * eckTowards.w, -0.5)) * (abs(c) < 0.01 ? 1.0 - 0.5 * c : (1.0 - exp(-c)) / c);
    return exp(-max(d - eckEnds.x, 0.0) * eckAway.w * mean) * (1.0 - smoothstep(eckEnds.y, eckEnds.z, d));
}

// the same of what stands where there is no air any more
float eckSkyLeft(vec3 way) {
    return way.y < 0.0004 ? 0.0 : exp(-max(exp(-max((eckEye.y - eckShine.w) * eckTowards.w, -0.5)) / (eckTowards.w * way.y) - eckEnds.x, 0.0) * eckAway.w);
}

// the light that goes through the water down to a thing in it, and from there to the eye: red goes first
vec3 eckDim(vec3 at) { return exp(-(distance(at, eckEye.xyz) + max(eckShine.w - at.y, 0.0)) * vec3(0.0024, 0.0006, 0.0005)); }

vec3 eckThrough(vec3 colour, vec3 at) {
    if (eckEye.w > 1.5)
        colour *= eckDim(at);
    return mix(eckAir(normalize(at - eckEye.xyz)), colour, eckLeft(at));
}
