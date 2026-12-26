// Hair in the water (0.9.80, the user: «Волосы под водой видны»). It lets some light through, so it is drawn after all that is solid, over the sheets of water, and a sheet leaves no depth behind: the hair of whoever had
// his head under water lay on top of the sea in its full colour. Once a sheet stands in the picture, what of the hair is under it goes the way of everything there (Deep.glsl): its light is left by the water over it,
// red first, and the water that is painted already shows instead. One text for the module in the game (eck_deep.c) and for the editor (Renderer.cs). It comes after no other.
//
// from — the eye; over: how high the sheet over this head lies, 1 — it is painted already, 1 — a sea, 0 — a pool
vec4 eckDrowned(vec4 colour, vec3 at, vec3 from, vec4 over) {
    if (over.y < 0.5 || at.y >= over.x || from.y <= over.x)
        return colour;
    float c = abs(normalize(at - from).y), path = (over.x - at.y) * (1.0 / sqrt(1.0 - (1.0 - c * c) * 0.565) + 0.85);
    vec3 left = exp(-path * mix(vec3(0.0135, 0.0070, 0.0100), vec3(0.0130, 0.0045, 0.0036), over.z)) * 0.84 * (0.98 - 0.98 * pow(1.0 - c, 5.0));
    float most = max(max(left.r, left.g), max(left.b, 0.0001));
    return vec4(colour.rgb * left / most, colour.a * most);
}
