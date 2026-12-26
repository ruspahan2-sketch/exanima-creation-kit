namespace Eck.Editor.Render;

/// <summary>
/// GLSL sources (the header with #version comes from <see cref="GlDevice.ShaderHeader"/>). The look follows the
/// game's own shaders as read from its files and exe (work/research/r4/REPORT.md): linear lighting into an 8-bit
/// sRGB target, the game's light falloff and units, GGX specular, then its bloom and tone curve. The game's voxel
/// light volume is not ported: a wide share of each light stands in for it. Matrices are System.Numerics ones
/// uploaded as stored, so "M * v" here is "v · M" in C#.
/// </summary>
public static class Shaders
{
    public const int MaxLights = 16;
    public const int MaxShadows = 8;

    // material flags (uFlags)
    public const int FlagAlbedo = 1, FlagNormal = 2, FlagSpecular = 4, FlagAlphaTest = 8, FlagOpacityOnly = 16,
        FlagWorldUv = 32, FlagUnlit = 64, FlagDyed = 128, FlagGlossMap = 256, FlagHeight = 512, FlagReliefShadow = 1024, FlagHair = 2048, FlagSkin = 4096, FlagPlant = 8192;

    public const string LitVertex = """
        layout(location = 0) in vec3 aPos;
        layout(location = 1) in vec3 aNormal;
        layout(location = 2) in vec2 aUv;
        layout(location = 3) in vec4 aM0;
        layout(location = 4) in vec4 aM1;
        layout(location = 5) in vec4 aM2;
        layout(location = 6) in vec4 aM3;
        layout(location = 7) in vec4 aTint;
        #ifdef GROUND
        layout(location = 8) in vec4 aShares;
        layout(location = 9) in uint aKinds;
        out vec4 vShares;
        flat out uint vKinds;
        #endif
        uniform mat4 uViewProj;
        invariant gl_Position;
        out vec3 vWorld;
        out vec3 vNormal;
        out vec2 vUv;
        out vec4 vTint;
        void main() {
            #ifdef GROUND
            vShares = aShares;
            vKinds = aKinds;
            #endif
            mat4 world = mat4(aM0, aM1, aM2, aM3);
            vec4 wp = world * vec4(aPos, 1.0);
            vWorld = wp.xyz;
            vNormal = mat3(world) * aNormal;
            vUv = aUv;
            vTint = aTint;
            gl_Position = uViewProj * wp;
        }
        """;

    public const string LitFragment = """
        #define MAX_LIGHTS 16
        in vec3 vWorld;
        in vec3 vNormal;
        in vec2 vUv;
        in vec4 vTint;
        out vec4 oColor;

        // the haze of the free camera (0.9.78; Renderer.Air.cs)
        //<air>

        #ifdef GROUND
        // the ground (0.9.70): four materials of its palette to a triangle, laid one over another in the order of the palette
        in vec4 vShares;
        flat in uint vKinds;
        uniform highp sampler2DArray uGroundColour;     // rgb — the picture, a — the mask of the edge
        uniform highp sampler2DArray uGroundRelief;     // rg — relief, b — gloss
        uniform vec4 uGroundTint[32];                   // rgb linear, w = repeats to a centimetre
        uniform vec4 uGroundEdge[32];                   // sharpness of the edge: xy of the colour, zw of the relief
        uniform vec4 uGroundMore[32];                   // gloss, relief, how much it hides, number in the stacks (+ 100 with a mask)
        #elif defined(WATER)
        // water (0.9.72): what lies on its sheet at a place now
        uniform sampler2D uWtrMap;
        // (nobody splashes in this view: the place of that picture has what lies behind the water)
        #define uWtrRip uWtrMap
        uniform sampler2D uWtrSmall;
        uniform sampler2D uWtrSwell;
        uniform vec4 uWtrAt;
        uniform vec3 uWtrRipAt;
        uniform float uWtrTime;
        uniform float uWtrLight;
        uniform vec4 uWtrEye;
        #define WTR_FOOT(at) max(length(dFdx(at)), length(dFdy(at)))
        //<water>
        uniform sampler2D eckDeepTex;
        uniform sampler2D eckBackTex;
        uniform vec4 eckAt[1];
        uniform vec4 eckLens[1];
        uniform vec4 eckAxes[3];
        uniform vec4 eckZ;
        #define eckFrom eckEye.xyz
        //<deep>
        #else
        uniform sampler2D uAlbedo;
        uniform sampler2D uNormalMap;
        uniform sampler2D uSpecMap;
        // height map (layer H): x = MatDsp (parallax), y = DspSdw.x (self-shadow step), z = DspSdw.z (own height lift)
        uniform sampler2D uHeightMap;
        // what the surface shines with by itself: linear colour, w = 1 with a picture of it (the game's MatEmi × EmiTex)
        uniform sampler2D uEmissiveMap;
        #endif
        uniform vec4 uRelief;
        uniform vec4 uEmissive;
        // hair: how much of a strand is still seen (1 — all, less on a rotten body); the water over it (Hair.glsl)
        uniform float uThickness;
        uniform vec4 eckOver;
        // skin, wax, marble (the game's shadesss_f): the share of the colour that light goes through, linear; w — the level of
        // the normal map that light sees
        uniform vec4 uSss;
        uniform int uFlags;
        // material diffuse colour, linear (the game multiplies the texture by it); alpha = opacity
        uniform vec4 uColor;
        // rgb: F0 (linear specular colour × level), w: gloss (roughness = 1 − gloss × map)
        uniform vec4 uSpec;
        uniform vec3 uCamPos;
        // the level's indirect light colour: linear(ambient colour) × 15, as the game's "Ambient.xyz"
        uniform vec3 uAmbient;
        // stand-in for the game's voxel light volume (not ported): a base level and a wide share of each light
        uniform vec3 uGiBase;
        // how far a light's indirect share reaches: (1 − uGiReach·d/range)²
        uniform float uGiReach;
        // a faint long tail of the same light: the game's volume carries a light far through a room
        uniform float uGiTail;
        // less light than this is not seen in this level
        uniform float uFaint;
        uniform float uExposure;
        uniform float uNormalY;
        uniform int uLightCount;
        uniform vec4 uLightPos[MAX_LIGHTS];     // xyz, w = range
        uniform vec4 uLightColor[MAX_LIGHTS];   // rgb = linear colour × intensity × 2/π, w = shadow slot + 1
        uniform vec4 uLightGi[MAX_LIGHTS];      // rgb = share for the indirect stand-in, w = shadow blur radius
        uniform vec4 uLightShape[MAX_LIGHTS];   // the game's shape (y, k, 1/(2^k − 1)); (1, 1, 1) = the same every way
        uniform samplerCubeShadow uShadow0;
        uniform samplerCubeShadow uShadow1;
        uniform samplerCubeShadow uShadow2;
        uniform samplerCubeShadow uShadow3;
        uniform samplerCubeShadow uShadow4;
        uniform samplerCubeShadow uShadow5;
        uniform samplerCubeShadow uShadow6;
        uniform samplerCubeShadow uShadow7;
        uniform float uShadowNear;
        uniform vec4 uShadowFarA;
        uniform vec4 uShadowFarB;
        // cutaway: walls between the camera and the character are cut above uCut.w
        uniform int uCutOn;
        uniform vec4 uCut;
        // the sky (0.9.69): the sun or the moon — a light from one side with a flat shadow map; what is seen from above is lit by the sky;
        // fog by the distance; how wet everything is
        uniform int uSunOn;
        uniform vec3 uSunDir;
        uniform vec4 uSunColor;                 // rgb = linear colour × strength × 2/π, w = blur of its shadow
        uniform mat4 uSunMat;
        uniform mat4 uAboveMat;
        uniform highp sampler2DShadow uSunShadow;
        uniform highp sampler2DShadow uAboveShadow;
        uniform sampler2D uWide;                // how much ground lies open round a place, 0…1
        uniform vec4 uWideAt;                   // its corner, 1 / its size
        uniform vec3 uSkyLight;
        uniform float uSunBack;                 // how much of the sun comes back from the ground
        uniform float uSkyMirror;               // how bright the sky is in what mirrors it
        uniform float uSkyUp;                   // how much more of that light falls on what faces the sky
        uniform vec4 uFogAway;                  // rgb, w = 1 / how far one sees
        uniform vec3 uFogTowards;
        uniform float uFogLight;                // how the air of an open place shines
        uniform float uWet;

        // the exact sRGB curve (the game's textures are sRGB formats, its colours go through FUN_100269c30)
        vec3 toLinear(vec3 c) {
            c = clamp(c, 0.0, 1.0);
            return mix(c / 12.92, pow((c + 0.055) / 1.055, vec3(2.4)), step(vec3(0.04045), c));
        }

        // normal mapping without stored tangents (screen-space derivatives)
        mat3 cotangentFrame(vec3 n, vec3 p, vec2 uv) {
            vec3 dp1 = dFdx(p);
            vec3 dp2 = dFdy(p);
            vec2 duv1 = dFdx(uv);
            vec2 duv2 = dFdy(uv);
            vec3 dp2perp = cross(dp2, n);
            vec3 dp1perp = cross(n, dp1);
            vec3 t = dp2perp * duv1.x + dp1perp * duv2.x;
            vec3 b = dp2perp * duv1.y + dp1perp * duv2.y;
            float m = max(dot(t, t), dot(b, b));
            if (m < 1e-20) return mat3(vec3(0.0), vec3(0.0), n);
            float inv = inversesqrt(m);
            return mat3(t * inv, b * inv, n);
        }

        // (with its gradients given: ANGLE, which makes Direct3D's shaders of these, computes both sides of every branch that has an ordinary texture() in it, and that was
        // all eight lamps' shadows for each lamp and every dot: nine tenths of the time of a frame)
        float shadowTap(int slot, vec4 c) {
            if (slot == 0) return textureGrad(uShadow0, c, vec3(0.0), vec3(0.0));
            if (slot == 1) return textureGrad(uShadow1, c, vec3(0.0), vec3(0.0));
            if (slot == 2) return textureGrad(uShadow2, c, vec3(0.0), vec3(0.0));
            if (slot == 3) return textureGrad(uShadow3, c, vec3(0.0), vec3(0.0));
            if (slot == 4) return textureGrad(uShadow4, c, vec3(0.0), vec3(0.0));
            if (slot == 5) return textureGrad(uShadow5, c, vec3(0.0), vec3(0.0));
            if (slot == 6) return textureGrad(uShadow6, c, vec3(0.0), vec3(0.0));
            return textureGrad(uShadow7, c, vec3(0.0), vec3(0.0));
        }

        float farOf(int slot) {
            if (slot < 4) return slot == 0 ? uShadowFarA.x : (slot == 1 ? uShadowFarA.y : (slot == 2 ? uShadowFarA.z : uShadowFarA.w));
            return slot == 4 ? uShadowFarB.x : (slot == 5 ? uShadowFarB.y : (slot == 6 ? uShadowFarB.z : uShadowFarB.w));
        }

        // the game's lookup: 8 samples on a disk turned per pixel, radius (1 + softness) × 0.005, reference
        // distance shortened by 2.5 % (work/research/r4/REPORT.md §5)
        float shadowAt(int slot, vec3 d, float radius) {
            vec3 a = abs(d);
            float z = max(a.x, max(a.y, a.z));
            float far = farOf(slot);
            float n = uShadowNear;
            float zb = max(z * 0.975, n + 0.01);
            float ndc = (far + n) / (far - n) - (2.0 * far * n) / ((far - n) * zb);
            float ref = ndc * 0.5 + 0.5;
            vec3 l = d / length(d);
            // a frame round the direction (the game's own formula breaks down at l.z = -1; this one does not)
            float s = l.z >= 0.0 ? 1.0 : -1.0;
            float k = -1.0 / (s + l.z);
            float b = l.x * l.y * k;
            vec3 ax = vec3(1.0 + s * l.x * l.x * k, s * b, -s * l.x);
            vec3 ay = vec3(b, s + l.y * l.y * k, -l.y);
            float ang = fract(gl_FragCoord.x * 3.555713358 + gl_FragCoord.y * 0.309269245) * 3.14159265;
            vec2 rb = vec2(sin(ang), cos(ang));
            float sum = 0.0;
            for (int j = 0; j < 8; j++) {
                float t = (float(j) + 0.5) / 8.0;
                float r = sqrt(t);
                float phi = float(j) * 2.39996323;
                vec2 smp = vec2(cos(phi), sin(phi)) * r;
                vec2 rs = vec2(smp.x * rb.y - smp.y * rb.x, smp.x * rb.x + smp.y * rb.y);
                sum += shadowTap(slot, vec4(l + (ax * rs.x + ay * rs.y) * radius, ref));
            }
            return sum * 0.125;
        }

        // the shadow of a flat map: 8 samples on a disk turned per pixel, as the game's lookup of its sun
        float flatShadow(highp sampler2DShadow map, vec3 at, mat4 m, float radius, float bias) {
            vec3 p = (m * vec4(at, 1.0)).xyz * 0.5 + 0.5;
            if (any(lessThan(p, vec3(0.0))) || any(greaterThan(p, vec3(1.0))))
                return 1.0;
            float ang = fract(gl_FragCoord.x * 3.555713358 + gl_FragCoord.y * 0.309269245) * 3.14159265;
            vec2 rb = vec2(sin(ang), cos(ang));
            float sum = 0.0;
            for (int j = 0; j < 8; j++) {
                float r = sqrt((float(j) + 0.5) / 8.0) * radius;
                float phi = float(j) * 2.39996323;
                vec2 smp = vec2(cos(phi), sin(phi)) * r;
                sum += textureGrad(map, vec3(p.xy + vec2(smp.x * rb.y - smp.y * rb.x, smp.x * rb.x + smp.y * rb.y), p.z - bias), vec2(0.0), vec2(0.0));
            }
            return sum * 0.125;
        }

        // how much of a light comes to a point: its cube, or the flat map of the sun
        float litAt(bool sunny, int slot, vec3 at, vec3 from, float radius) {
            if (sunny)
                return flatShadow(uSunShadow, at, uSunMat, radius, 0.0004);
            return slot >= 0 ? shadowAt(slot, at - from, radius) : 1.0;
        }

        // the surface's normal bent by a texel of its normal map (the frame of the texture on the surface)
        vec3 bent(vec2 nm, mat3 tbn, vec3 geo) {
            nm = nm * 2.0 - 1.0;
            nm.y *= uNormalY;
            vec3 mapped = tbn * vec3(nm, sqrt(max(0.0, 1.0 - dot(nm, nm))));
            float len2 = dot(mapped, mapped);
            vec3 n = geo;
            if (len2 > 1e-8 && !isnan(len2) && !isinf(len2))
                n = mapped * inversesqrt(len2);
            return dot(n, geo) < 0.05 ? geo : n;
        }

        // the game's highlight on hair ("AnisoD2" of shadehar_f): wide across the strands, narrow along them
        float aniso(float NdH, float rx, float ry, float XdH, float YdH) {
            float cos2 = NdH * NdH;
            float x = XdH / rx, y = YdH / ry;
            float d = cos2 + (1.0 - cos2) * (x * x + y * y);
            return 1.0 / (3.14159265 * rx * ry * d * d);
        }

        void main() {
            if (uCutOn != 0 && vWorld.y > uCut.w && dot(vWorld.xz, uCut.xy) < uCut.z)
                discard;
            vec2 uv = (uFlags & 32) != 0 ? vec2(vWorld.x / 600.0, -vWorld.z / 600.0) : vUv;
            vec3 geo = normalize(vNormal);
            // (grass is lit as its ground, from whatever side a blade is seen)
            if (!gl_FrontFacing && (uFlags & 8192) == 0)
                geo = -geo;
            // texture frame from the screen derivatives: tbn[0] = the way u grows, tbn[1] = the way v grows
            #ifdef GROUND
            // (terrain_col, terrain_nrm, terrain_msk of the game: the first lies whole, each next over what is under it, its edge by its mask)
            // the game bakes that into pages and makes them smaller for the distance: here a pixel far off is made of four, each with edges of its own, or small stones glitter
            vec3 taps[4];
            for (int t = 0; t < 4; t++)
                taps[t] = vec3(0.0);
            vec2 wuv = vec2(vWorld.x, -vWorld.z), wdx = dFdx(wuv), wdy = dFdy(wuv);
            int most = max(dot(wdx, wdx), dot(wdy, wdy)) > 0.16 ? 4 : 1;
            float finer = most == 4 ? 0.5 : 1.0;
            vec2 bumps = vec2(0.0);
            float shine = 0.0, under = 0.0, alpha = 1.0;
            for (int i = 0; i < 4; i++) {
                uint kind = (vKinds >> uint(8 * i)) & 255u;
                if (kind > 31u)
                    break;
                float share = vShares[i];
                under += share;
                float over = i == 0 ? 1.0 : share / max(under, 0.0001);
                vec4 tint = uGroundTint[kind], edge = uGroundEdge[kind], more = uGroundMore[kind];
                vec2 guv = wuv * tint.w, gdx = wdx * tint.w * finer, gdy = wdy * tint.w * finer;
                float layer = more.w >= 100.0 ? more.w - 100.0 : more.w;
                vec4 rel = layer < 0.0 ? vec4(0.5, 0.5, 1.0, 1.0) : textureGrad(uGroundRelief, vec3(guv, layer), wdx * tint.w * (most == 1 ? 1.0 : 2.0), wdy * tint.w * (most == 1 ? 1.0 : 2.0));
                bool masked = i > 0 && more.w >= 100.0;
                float mask = 0.0, hides = 0.0;
                for (int t = 0; t < most; t++) {
                    vec2 aside = most == 1 ? vec2(0.0) : vec2((t & 1) == 0 ? -0.5 : 0.5, t < 2 ? -0.5 : 0.5);
                    vec4 pic = layer >= 0.0 ? textureGrad(uGroundColour, vec3(guv + gdx * aside.x + gdy * aside.y, layer), gdx, gdy) : vec4(1.0);
                    vec3 col = (layer >= 0.0 ? toLinear(pic.rgb) : vec3(1.0)) * tint.rgb;
                    float c = masked ? clamp((over * edge.y - 1.0 + pic.a) * edge.x, 0.0, 1.0) : over;
                    taps[t] = taps[t] * (masked ? clamp(1.0 - c * more.z, 0.0, 1.0) : 1.0 - c) + col * c;
                    mask += pic.a;
                    hides += c;
                }
                mask /= float(most);
                hides /= float(most);
                shine = shine * (masked ? clamp(1.0 - hides * more.z, 0.0, 1.0) : 1.0 - hides) + rel.b * more.x * hides;
                bumps = mix(bumps, (rel.rg * 2.0 - 1.0) * more.y, masked ? clamp((over * edge.w - 1.0 + mask) * edge.z, 0.0, 1.0) : over);
            }
            vec3 difCol = most == 1 ? taps[0] : (taps[0] + taps[1] + taps[2] + taps[3]) * 0.25;
            vec3 ax = normalize(vec3(1.0, 0.0, 0.0) - geo * geo.x), ay = cross(ax, geo);
            float up = sqrt(max(1.0 - dot(bumps, bumps), 0.001));
            vec3 n = normalize(ax * bumps.x - ay * bumps.y * uNormalY + geo * up), soft = n, through = vec3(0.0);
            vec4 smp = vec4(1.0);
            float dspVal = 0.0, specMask = min(difCol.r * 255.0, 1.0), rough = 1.0 - shine;
            vec3 f0 = vec3(0.04);
            bool skin = false;
            mat3 tbn = mat3(1.0);
            #elif defined(WATER)
            Water sea = wtrAt(vWorld.xz);
            if (sea.covers < 0.003)
                discard;
            geo = vec3(0.0, 1.0, 0.0);
            vec3 n = normalize(vec3(-sea.slope.x, 1.0, -sea.slope.y)), soft = n, through = vec3(0.0), difCol = sea.colour, f0 = uSpec.rgb;
            vec4 smp = vec4(1.0);
            float alpha = sea.covers * uColor.a, dspVal = 0.0, specMask = 1.0, rough = eckZ.z > 0.5 ? eckRough(vWorld, sea.foam) : 1.0 - uSpec.w * sea.gloss;
            bool skin = false;
            mat3 tbn = mat3(1.0);
            #else
            mat3 tbn = cotangentFrame(geo, vWorld, uv);
            vec2 uvDx = dFdx(uv), uvDy = dFdy(uv);
            // parallax as the game's q6 walls (r4 §4.3): the view in texture space, the height read four times
            float dspVal = 0.0;
            if ((uFlags & 512) != 0) {
                vec3 vw = normalize(vWorld - uCamPos);
                vec3 vt = vec3(dot(vw, tbn[0]), dot(vw, tbn[1]), dot(vw, geo));
                vec2 dsp = vt.xy * uRelief.x * (4.0 + vt.z * 3.0);
                uv = uv - dsp * (textureGrad(uHeightMap, uv, uvDx, uvDy).r - 0.5);
                for (int j = 0; j < 3; j++) {
                    dspVal = textureGrad(uHeightMap, uv, uvDx, uvDy).r - 0.5;
                    uv = uv - dsp * dspVal;
                }
            }
            vec4 smp = vec4(1.0);
            if ((uFlags & 1) != 0)
                smp = texture(uAlbedo, uv);
            float alpha = uColor.a * smp.a;
            vec3 difCol;
            if ((uFlags & 16) != 0) {
                // opacity mask: a dark one (colour 0) as the game, alpha = mask² (shadeopt_f);
                // cobwebs: the editor's soft grey
                difCol = uColor.rgb;
                alpha = dot(uColor.rgb, vec3(1.0)) <= 0.0 ? smp.a * smp.a : smp.a * 0.8;
            } else if ((uFlags & 128) != 0) {
                // dyed clothing: the texture is a grey shade map (0.5 = plain cloth), the item's dye is the tint
                difCol = toLinear(clamp(smp.rrr * 2.0 * vTint.rgb, 0.0, 1.0));
            } else if ((uFlags & 2048) != 0) {
                // hair: its colour goes into the light below, the texture's alpha is how thick the strands are
                difCol = toLinear(smp.rgb);
                alpha = uColor.a * clamp((smp.a - 1.0 + uThickness) / uThickness, 0.0, 1.0);
            } else {
                difCol = uColor.rgb * toLinear(smp.rgb);
            }
            if ((uFlags & 8) != 0 && smp.a < ((uFlags & 8192) != 0 ? 0.1 : 0.5))
                discard;

            vec3 n = geo;
            if ((uFlags & 2) != 0)
                n = bent(texture(uNormalMap, uv).rg, tbn, geo);
            // the light under the skin sees the relief blurred
            bool skin = (uFlags & 4096) != 0;
            vec3 soft = skin && (uFlags & 2) != 0 ? bent(textureLod(uNormalMap, uv, uSss.w).rg, tbn, geo) : n;
            vec3 through = vec3(0.0);

            // surface: GGX with Schlick-Smith visibility and Schlick Fresnel (shadeopt_f, r4 §4.3)
            vec3 f0 = uSpec.rgb;
            float rough = 1.0 - uSpec.w;
            float specMask = 1.0;
            if ((uFlags & 4) != 0) {
                vec3 s = texture(uSpecMap, uv).rgb;      // SpcRGM: r mask, g gloss, b metalness (linear)
                rough = 1.0 - uSpec.w * s.g;
                f0 = mix(vec3(0.04), toLinear(smp.rgb) * uSpec.rgb, s.b);
                difCol *= 1.0 - s.b;
                specMask = s.r;
            } else if ((uFlags & 256) != 0) {
                rough = 1.0 - uSpec.w * texture(uSpecMap, uv).r;
            }
            if ((uFlags & 8192) != 0) {
                // grass and bushes (shadegrs_f): the greener, the smoother
                vec3 leaf = toLinear(smp.rgb);
                float dull = clamp(1.0 - (leaf.g - leaf.r * 0.8) * 3.0, 0.01, 0.99);
                rough = dull * dull;
                specMask = 0.75;
            }
            #endif
            rough = clamp(rough, 0.0, 1.0);
            // rain on it: smoother and darker (shadeopt_f: Gloss² by the wetness; shadetrn_f: the colour)
            float wet = uWet * smoothstep(-0.2, 0.7, geo.y);
            rough = mix(rough, rough * rough, uWet);
            difCol = mix(difCol, min(difCol * difCol * 4.0, difCol), wet * 0.5);
            vec3 vwr = normalize(vWorld - uCamPos);
            float NdV = abs(dot(vwr, n));
            float k = (rough + 1.0) * (rough + 1.0) * 0.125;
            float gv = 1.0 / (NdV * (1.0 - k) + k);
            float r2 = rough * rough;
            r2 = r2 * r2;
            float dterm = gv * 0.25;

            // hair: the way across the strands (u) and along them (v)
            bool hair = (uFlags & 2048) != 0;
            vec3 across = vec3(1.0, 0.0, 0.0), along = vec3(0.0, 1.0, 0.0), rimCol = vec3(0.0);
            if (hair) {
                across = tbn[0] - n * dot(n, tbn[0]);
                float al = dot(across, across);
                across = al > 1e-10 ? across * inversesqrt(al) : normalize(cross(n, vec3(0.31, 0.95, 0.07)));
                along = cross(n, across);
                if (dot(along, tbn[1]) < 0.0)
                    along = -along;
                rimCol = normalize(uColor.rgb + vec3(1e-5)) * 0.6 + 0.4;
            }
            vec3 diffuse = vec3(0.0);
            vec3 spc = vec3(0.0);
            vec3 gi = uGiBase;
            // how much of the sky the place sees above it
            float open = 1.0, wide = 1.0;
            if (uSunOn != 0) {
                open = 0.12 + 0.88 * flatShadow(uAboveShadow, vWorld + geo * 30.0, uAboveMat, 0.02, 0.002);
                wide = texture(uWide, (vWorld.xz - uWideAt.xy) * uWideAt.zw).r;
            }
            if ((uFlags & 64) == 0) {
                if (uSunOn != 0)
                    // the light of the sky, and that of the sun that comes back from the ground: the more ground lies open round, the more of both the air holds
                    gi += (uSkyLight * (1.0 + uSkyUp * max(n.y, 0.0)) + uSunColor.rgb * uSunBack) * (open * wide);
                for (int i = 0; i <= MAX_LIGHTS; i++) {
                    bool sunny = i == uLightCount;
                    if (i > uLightCount || (sunny && uSunOn == 0))
                        break;
                    vec3 l = uSunDir, from = vec3(0.0), lightCol = uSunColor.rgb;
                    float dist = 100.0, shape = 1.0, atn = 1.0, blur = uSunColor.w;
                    int slot = -1;
                    if (!sunny) {
                        from = uLightPos[i].xyz;
                        lightCol = uLightColor[i].rgb;
                        blur = uLightGi[i].w;
                        vec3 lv = from - vWorld;
                        dist = length(lv);
                        float range = uLightPos[i].w;
                        slot = int(uLightColor[i].w + 0.5) - 1;
                        l = lv / max(dist, 0.001);
                        // a shaped light shines downwards (the game's Light[3i+2].yzw, r4 §7.1): both its direct and its
                        // indirect light are scaled by it, as the game's GI injection does
                        vec4 shp = uLightShape[i];
                        shape = max((exp2(shp.y * (l.y + (1.0 - l.y) * shp.x)) - 1.0) * shp.z, 0.0);
                        if (shape <= 0.0)
                            continue;
                        // indirect stand-in: a wide, soft share of the light, blocked by walls through its shadow
                        float gx = max(1.0 - uGiReach * dist / range, 0.0);
                        float gt = max(1.0 - 0.3 * dist / range, 0.0);
                        float g = gx * gx + uGiTail * gt * gt;
                        if (g > 0.0) {
                            vec3 more = uLightGi[i].rgb * (g * shape);
                            // (what adds less than a step of the picture needs no shadow looked up: that is eight samples for each lamp of a street)
                            if (slot >= 0 && max(more.r, max(more.g, more.b)) > uFaint)
                                more *= shadowAt(slot, vWorld + geo * 40.0 - from, 0.06);
                            gi += more;
                        }
                        // direct: falloff max(1 − 0.8·d/range, 0)^4 (r4 §4.4)
                        atn = max(1.0 - 0.8 * dist / range, 0.0);
                        if (atn <= 0.0)
                            continue;
                        atn = atn * atn;
                        atn = atn * atn;
                    }
                    if (hair) {
                        // the game's hair (shadehar_f, r4 §10): two highlights across the strands — one white, one of
                        // the hair's second colour — and a rim of its own colour, seen with the light behind it too
                        float hl = dot(n, l);
                        float hs = litAt(sunny, slot, vWorld + n * ((1.0 - abs(hl)) * dist * 0.008 + 1.0), from, blur);
                        vec3 hc = lightCol * (atn * hs * shape);
                        vec3 hv = normalize(l - vwr);
                        float vh = dot(vwr, hv);
                        float hd = max(-vh, 0.0);
                        float hf = 0.05 + 0.4 * exp2((-5.55473 * hd - 6.98316) * hd);
                        float th = dot(hv, across), bh = dot(hv, along), nh = dot(n, hv);
                        float ry = max(rough * rough, 1e-3);
                        float lit = max(hl, 0.0);
                        float geom = lit / (lit * (1.0 - k) + k);
                        vec3 hsp = hc * (hf * geom * dterm * 3.14159265);
                        spc += hsp * (aniso(nh, 0.8, ry * 0.4, th, bh + 0.05) * 0.1);
                        spc += hsp * f0 * (aniso(nh, 0.8, ry * 0.6, th, bh - 0.05) * 0.3);
                        vec3 hdf = hc * (1.0 - hf);
                        diffuse += hdf * uColor.rgb * (hl * 0.4);
                        float rim = 1.15 - abs(vh);
                        rim = rim * rim * max(hl + 0.75, 0.0);
                        diffuse += hdf * rimCol * (rim * rim);
                        continue;
                    }
                    float NdL = max(dot(n, l), 0.0);
                    if (skin) {
                        // shadesss_f: the lit share as anywhere, the other one goes round the edge of the light
                        float sb = dot(soft, l);
                        float sc = 0.5 + uSss.w * 0.05;
                        float wrap = max(sb + sc, 0.0);
                        wrap = min(wrap * wrap * 0.5, 0.5) + max(sb - 1.0 + sc, 0.0);
                        if (NdL <= 0.0 && wrap <= 0.0)
                            continue;
                        float ss = litAt(sunny, slot, vWorld + geo * ((1.0 - abs(dot(geo, l))) * dist * 0.008 + 1.0), from, blur);
                        vec3 fd = lightCol * (atn * ss * shape);
                        vec3 sv = normalize(l - vwr);
                        float sh1 = max(-dot(vwr, sv), 0.0);
                        vec3 sf = f0 + (vec3(1.0) - f0) * exp2((-5.55473 * sh1 - 6.98316) * sh1);
                        float nh = clamp(dot(n, sv), 0.0, 1.0);
                        float sp = nh * nh * (r2 - 1.0) + 1.0;
                        spc += fd * sf * (r2 * NdL / max(sp * sp * (NdL * (1.0 - k) + k), 1e-6) * dterm);
                        diffuse += fd * NdL;
                        through += fd * wrap;
                        continue;
                    }
                    // a face turned away from the light stays dark whatever its normal map says
                    float facing = smoothstep(0.0, 0.08, dot(geo, l));
                    if (NdL <= 0.0 || facing <= 0.0)
                        continue;
                    float sh = litAt(sunny, slot, vWorld + geo * ((1.0 - abs(dot(geo, l))) * dist * 0.008 + (sunny ? 2.0 : 1.0)), from, blur);
                    float w = atn * sh * facing * shape;
                    #if !defined(GROUND) && !defined(WATER)
                    // the relief shades itself (material option 0x100000; r4 §4.3): four heights towards the light
                    if ((uFlags & 1024) != 0) {
                        vec3 td = vec3(dot(l, tbn[0]), dot(l, tbn[1]), dot(l, geo));
                        float own = dspVal + uRelief.z + 0.5 + td.z * 0.1;
                        float stepUv = uRelief.y * (2.0 - td.z);
                        float lit = 0.0;
                        for (int j = 1; j <= 4; j++)
                            lit += clamp((own - textureGrad(uHeightMap, uv + td.xy * (stepUv * float(j)), uvDx, uvDy).r) * 20.0, 0.0, 1.0);
                        w *= lit * 0.25;
                    }
                    #endif
                    vec3 lc = lightCol;
                    vec3 lhv = normalize(l - vwr);
                    float hdv = max(-dot(vwr, lhv), 0.0);
                    vec3 fs = f0 + (vec3(1.0) - f0) * exp2((-5.55473 * hdv - 6.98316) * hdv);
                    float NdH = clamp(dot(n, lhv), 0.0, 1.0);
                    float b = NdH * NdH * (r2 - 1.0) + 1.0;
                    b = r2 * NdL / max(b * b * (NdL * (1.0 - k) + k), 1e-6);
                    spc += (b * dterm * w) * fs * lc;
                    diffuse += (w * NdL) * (vec3(1.0) - fs) * lc;
                }
            }
            // the game's volume is an 8-bit texture, and its lookup lifts dark values (piece "ambient", r4 §6.1)
            gi = min(gi, vec3(1.0));
            float a = length(gi);
            float lift = uSunOn != 0 ? (1.0 - a) * (1.0 - a) * 0.08 / (a + 0.035) + a : (1.0 - a) * (1.0 - a) * 0.03 / (a + 0.016) + (a * 0.47 + 0.53);
            vec3 amb = gi * uAmbient * lift;
            #ifdef WATER
            if (eckZ.z > 0.5) {
                // one sees into it: what lies behind it is in the picture already, haze and all
                vec4 raw = vec4(sea.foam, sea.play, sea.damp, sea.there);
                oColor = vec4(clamp(eckWater(vWorld, n, raw, vec2(sqrt(min(sea.deep / 400.0, 1.0)), sea.wild), (diffuse + amb) * uExposure, spc * uExposure, amb * (0.25 * uExposure), 0).rgb, 0.0, 1.0), 1.0);
                return;
            }
            #endif
            vec3 color;
            if ((uFlags & 64) != 0) {
                color = difCol;
            } else if (skin) {
                #if defined(GROUND) || defined(WATER)
                vec3 below = difCol;
                #else
                vec3 below = (uFlags & 1) != 0 ? uColor.rgb * toLinear(textureLod(uAlbedo, uv, 1.5).rgb) : difCol;
                #endif
                vec3 sr = f0 + (vec3(1.0) - f0) * exp2((-5.55473 * NdV - 6.98316) * NdV);
                color = (diffuse + amb) * (vec3(1.0) - uSss.rgb) * difCol + (through + amb) * uSss.rgb * below + spc + amb * 0.25 * gv * NdV * sr;
            } else if (hair) {
                color = max(diffuse + amb * uColor.rgb * (1.5 + dot(vwr, n) * 0.75), 0.0) * difCol + spc;
            } else {
                gv = gv * NdV;
                // without the self-shadow the game darkens the lowest third of the relief in the indirect light
                float hollow = (uFlags & 1536) == 512 ? min(dspVal + 1.2, 1.0) : 1.0;
                color = (diffuse + amb * hollow) * difCol;
                vec3 fr = f0 + (vec3(1.0) - f0) * exp2((-5.55473 * NdV - 6.98316) * NdV);
                spc += amb * 0.25 * gv * fr;
                // what is smooth mirrors the sky over it (the game asks its voxels): water, wet stones
                if (uSunOn != 0 && rough < 0.6)
                    spc += fr * mix(uSkyLight, vec3(1.1, 1.0, 0.82) * dot(uSkyLight, vec3(0.3333)), 0.8) * (uSkyMirror * open * (1.0 - rough) * (1.0 - rough) * clamp(reflect(vwr, n).y * 1.5 + 0.2, 0.0, 1.0));
                color += spc * specMask;
            }
            if (any(isnan(color)) || any(isinf(color)))
                color = vec3(0.0);
            if (dot(uEmissive.rgb, vec3(1.0)) > 0.0) {
                vec4 glow = vec4(uEmissive.rgb * vTint.w, 1.0);
                #if !defined(GROUND) && !defined(WATER)
                if (uEmissive.w > 0.5) {
                    vec4 e = texture(uEmissiveMap, uv);
                    glow = vec4(glow.rgb * toLinear(e.rgb), e.a);
                }
                #endif
                color += glow.rgb;
                // glass of a lamp, crystals: nothing but their own glow (shadeopt_f without MatAmbDif)
                if ((uFlags & 64) != 0) {
                    color = glow.rgb;
                    alpha = glow.a;
                }
            }
            color *= uExposure;
            if (eckEye.w > 0.5) {
                // (what has nothing but an opacity goes by that)
                if ((uFlags & 16) != 0)
                    alpha *= eckLeft(vWorld);
                else
                    color = eckThrough(color, vWorld);
            } else if (uFogAway.w > 0.0) {
                // the game's fog (fog.glsl, mode 1): a layer ten and a half metres high; what stands in it is lost by the square of the way, the air shines with the light it has
                vec3 ray = vWorld - uCamPos;
                float part = uCamPos.y > 1050.0 ? clamp((vWorld.y - 1050.0) / min(ray.y, -0.001), 0.0, 1.0) : 1.0;
                float left = 1.0 - min(length(ray) * part * uFogAway.w, 1.0);
                vec3 fog = mix(uFogAway.rgb, uFogTowards, dot(vwr, uSunDir) * 0.5 + 0.5);
                #ifdef WATER
                // (it is laid over what has its fog already)
                fog *= alpha;
                #endif
                color = color * (left * left) + fog * (uFogLight * open * (1.0 - left * left * left));
            }
            // linear out: the target is 8-bit sRGB, values above 1 clip as in the game
            oColor = vec4(clamp(color, 0.0, 1.0), alpha);
            #if !defined(GROUND) && !defined(WATER)
            if (hair)
                oColor = eckDrowned(oColor, vWorld, eckEye.xyz, eckOver);
            #endif
        }
        """;

    /// <summary>
    /// The sky behind everything, for the free camera, and the sea that goes on past the rim of the level (Sky.glsl: the module shows the same in the game). The game's own camera looks down and never sees it;
    /// where there is no sea it is dark under the edge of the earth, so that a level is seen from above on a dark ground, as there.
    /// </summary>
    public const string SkyFragment = """
        in vec2 vUv;
        out vec4 oColor;
        uniform mat4 uInverse;
        //<air>
        void main() {
            vec4 far = uInverse * vec4(vUv * 2.0 - 1.0, 1.0, 1.0), near = uInverse * vec4(vUv * 2.0 - 1.0, -1.0, 1.0);
            vec3 d = normalize(far.xyz / far.w - near.xyz / near.w), col = eckBehindAll(d);
            if (eckSun.w < -1e8)
                col *= 1.0 - smoothstep(0.03, 0.30, -d.y);
            oColor = vec4(clamp(col, 0.0, 1.0), 1.0);
        }
        """;

    public const string DepthVertex = """
        layout(location = 0) in vec3 aPos;
        layout(location = 2) in vec2 aUv;
        layout(location = 3) in vec4 aM0;
        layout(location = 4) in vec4 aM1;
        layout(location = 5) in vec4 aM2;
        layout(location = 6) in vec4 aM3;
        uniform mat4 uViewProj;
        invariant gl_Position;
        out vec2 vUv;
        void main() {
            vUv = aUv;
            mat4 world = mat4(aM0, aM1, aM2, aM3);
            vec4 wp = world * vec4(aPos, 1.0);
            gl_Position = uViewProj * wp;
        }
        """;

    public const string DepthFragment = """
        in vec2 vUv;
        uniform sampler2D uAlbedo;
        uniform int uAlphaTest;
        void main() {
            if (uAlphaTest != 0 && texture(uAlbedo, vUv).a < 0.5)
                discard;
        }
        """;

    /// <summary>What is chosen, as a white shape (drawn with <see cref="DepthVertex"/>) for its outline.</summary>
    public const string MaskFragment = """
        in vec2 vUv;
        uniform sampler2D uAlbedo;
        uniform int uAlphaTest;
        out vec4 oColor;
        void main() {
            if (uAlphaTest != 0 && texture(uAlbedo, vUv).a < 0.5)
                discard;
            oColor = vec4(1.0);
        }
        """;

    /// <summary>The outline of the chosen shapes, as Blender draws it: orange just outside the shape, the shape itself untouched.</summary>
    public const string OutlineFragment = """
        in vec2 vUv;
        uniform sampler2D uTex;
        uniform vec2 uPixel;
        out vec4 oColor;
        void main() {
            float inside = texture(uTex, vUv).r;
            float near = 0.0, far = 0.0;
            for (int i = 0; i < 16; i++) {
                float a = float(i) * 0.39269908;
                vec2 d = vec2(cos(a), sin(a)) * uPixel;
                near = max(near, texture(uTex, vUv + d * 1.5).r);
                far = max(far, texture(uTex, vUv + d * 2.7).r);
            }
            float line = max(near, far * 0.75) * (1.0 - inside);
            oColor = vec4(1.0, 0.62, 0.18, line);
        }
        """;

    public const string LineVertex = """
        layout(location = 0) in vec3 aPos;
        layout(location = 1) in vec4 aColor;
        uniform mat4 uViewProj;
        out vec4 vColor;
        void main() {
            vColor = aColor;
            gl_Position = uViewProj * vec4(aPos, 1.0);
        }
        """;

    // helper lines are meant in screen colours: undo the sRGB target and the tone curve the frame goes through
    public const string LineFragment = """
        in vec4 vColor;
        out vec4 oColor;
        void main() {
            vec3 c = clamp(vColor.rgb, 0.0, 1.0);
            c = mix(c / 12.92, pow((c + 0.055) / 1.055, vec3(2.4)), step(vec3(0.04045), c));
            c = min(c, vec3(0.999));
            vec3 b = 0.55 * c / (7.05 - 6.5 * c);
            c = (sqrt(0.01 + 3.6 * b) - 0.1) / 1.8;
            oColor = vec4(c, vColor.a);
        }
        """;

    /// <summary>Additive soft glow (flames): a camera-facing quad from the line buffer layout (position + colour, uv in colour.a).</summary>
    // A torch flame: a camera-facing quad standing on the fire point (aColor.a = size), drawn additively.
    // The tongue narrows to its tip, sways and flickers with time; a faint glow sits round its base.
    public const string GlowVertex = """
        layout(location = 0) in vec3 aPos;
        layout(location = 1) in vec4 aColor;
        layout(location = 2) in vec2 aCorner;
        uniform mat4 uViewProj;
        uniform vec3 uRight;
        uniform vec3 uUp;
        out vec4 vColor;
        out vec2 vCorner;
        out float vSeed;
        void main() {
            vColor = aColor;
            vCorner = aCorner;
            vSeed = fract(sin(dot(aPos.xz, vec2(12.9898, 78.233))) * 43758.5453) * 6.2831;
            float s = aColor.a;
            // 0.6 s to each side; from 0.4 s below the fire point to 1.6 s above it
            vec3 p = aPos + uRight * (aCorner.x * s * 0.6) + uUp * ((aCorner.y + 0.6) * s);
            gl_Position = uViewProj * vec4(p, 1.0);
        }
        """;

    public const string GlowFragment = """
        in vec4 vColor;
        in vec2 vCorner;
        in float vSeed;
        uniform float uTime;
        out vec4 oColor;
        void main() {
            float t = (vCorner.y + 0.6) / 1.6;            // 0 at the fire point, 1 at the top of the quad
            float time = uTime + vSeed;
            float height = 0.74 + 0.1 * sin(time * 9.7) + 0.05 * sin(time * 17.3 + 1.3);
            float h = clamp(t / height, 0.0, 1.0);
            float sway = (sin(time * 7.1 + t * 5.0) * 0.6 + sin(time * 12.7 + t * 9.0) * 0.4) * 0.1 * max(t, 0.0);
            float dx = vCorner.x - sway;
            float w = 0.42 * pow(1.0 - h, 0.7) * smoothstep(-0.06, 0.06, t);
            float inside = t < height ? 1.0 : 0.0;
            float body = clamp(1.0 - abs(dx) / max(w, 1e-3), 0.0, 1.0) * inside;
            float core = clamp(1.0 - abs(dx) / max(w * 0.5, 1e-3), 0.0, 1.0) * inside * (1.0 - smoothstep(0.05, 0.55, h));
            vec2 hc = vec2(vCorner.x * 0.9, (vCorner.y + 0.35) * 1.1);
            float halo = exp(-dot(hc, hc) * 3.5) * 0.22;
            vec3 col = vColor.rgb * (pow(body, 0.7) * 1.1 + halo) + vec3(1.0, 0.88, 0.6) * core * 0.9;
            oColor = vec4(col, 1.0);
        }
        """;

    /// <summary>
    /// Fire particles with the game's flame texture (FirePrt02.rfi, a 2 × 2 atlas of flame puffs): camera-facing
    /// quads built on the CPU (position, linear colour × weight in aColor, atlas uv), drawn additively. The texture's
    /// colour is sRGB-decoded here like any diffuse map; its alpha is the puff's shape.
    /// </summary>
    public const string FlameVertex = """
        layout(location = 0) in vec3 aPos;
        layout(location = 1) in vec4 aColor;
        layout(location = 2) in vec2 aUv;
        uniform mat4 uViewProj;
        out vec4 vColor;
        out vec2 vUv;
        void main() {
            vColor = aColor;
            vUv = aUv;
            gl_Position = uViewProj * vec4(aPos, 1.0);
        }
        """;

    public const string FlameFragment = """
        in vec4 vColor;
        in vec2 vUv;
        uniform sampler2D uFire;
        out vec4 oColor;
        void main() {
            vec4 t = texture(uFire, vUv);
            vec3 c = mix(t.rgb / 12.92, pow((t.rgb + 0.055) / 1.055, vec3(2.4)), step(vec3(0.04045), t.rgb));
            oColor = vec4(vColor.rgb * c * (t.a * vColor.a), 1.0);
        }
        """;

    public const string CopyVertex = """
        out vec2 vUv;
        void main() {
            vec2 p = vec2(float((gl_VertexID << 1) & 2), float(gl_VertexID & 2));
            vUv = p;
            gl_Position = vec4(p * 2.0 - 1.0, 0.0, 1.0);
        }
        """;

    public const string CopyFragment = """
        in vec2 vUv;
        uniform sampler2D uTex;
        out vec4 oColor;
        void main() {
            oColor = vec4(texture(uTex, vUv).rgb, 1.0);
        }
        """;

    /// <summary>Bloom bright pass (the game's "bloomfilter"): scene → half size.</summary>
    public const string BrightFragment = """
        in vec2 vUv;
        uniform sampler2D uTex;
        out vec4 oColor;
        void main() {
            vec3 c = texture(uTex, vUv).rgb;
            oColor = vec4((c + c * c) * 0.8, 1.0);
        }
        """;

    /// <summary>
    /// The game's bloom blur ("blurconv_x/y"): centre + 15 pairs of taps 2 half-size pixels apart, weights from
    /// FUN_100201c10 (r4 §3.6).
    /// </summary>
    public const string BlurFragment = """
        in vec2 vUv;
        uniform sampler2D uTex;
        uniform vec2 uStep;
        uniform float uWeights[16];
        out vec4 oColor;
        void main() {
            vec3 sum = texture(uTex, vUv).rgb * uWeights[0];
            for (int i = 1; i < 16; i++) {
                vec2 o = uStep * float(i);
                sum += (texture(uTex, vUv + o).rgb + texture(uTex, vUv - o).rgb) * uWeights[i];
            }
            oColor = vec4(sum, 1.0);
        }
        """;

    /// <summary>
    /// The game's "postprocess" (r4 §3.6, Desat 0, bloom amount 1): brightening curve b = 0.9c² + 0.1c,
    /// c' = 7.05b / (6.5b + 0.55), then a screen blend with the squared bloom; out as sRGB.
    /// </summary>
    public const string PostFragment = """
        in vec2 vUv;
        uniform sampler2D uTex;
        uniform sampler2D uBloom;
        uniform float uBloomOn;
        out vec4 oColor;
        void main() {
            vec3 col = texture(uTex, vUv).rgb;
            vec3 b = col * col * 0.9 + col * 0.1;
            col = b * 7.05 / (b * 6.5 + 0.55);
            vec3 blm = max(texture(uBloom, vUv).rgb - 0.03, 0.0) * 1.75 * uBloomOn;
            blm = 1.0 - blm * blm;
            col = 1.0 - clamp((1.0 - col) * blm, 0.0, 1.0);
            col = clamp(col, 0.0, 1.0);
            col = mix(col * 12.92, 1.055 * pow(col, vec3(1.0 / 2.4)) - 0.055, step(vec3(0.0031308), col));
            oColor = vec4(col, 1.0);
        }
        """;
}
