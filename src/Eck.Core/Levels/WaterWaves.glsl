// A piece of water that meets itself at its edges, at a moment: how it leans by the sum of many waves (WaterWaves.cs, the user's point 68). GLSL 1.50 and ES 3.00. Whoever takes it in gives these, and calls
// wtrWaves for every texel:
//   uWave      two sets of waves, one after another: how many radians a centimetre along X and along Z is worth, where in the wave the corner of the picture is now, how much it leans
//   uWaveSize  how many centimetres a texel of the picture covers

const int WTR_WAVES = 36;

vec2 wtrWaveSet(int from, vec2 p)
{
    // The crests draw the water together and the hollows let it go: what is at p has come from q. So a wave is sharp above and long below, as on water, and not even as a sine
    const float sharp = 0.27;
    vec2 q = p;
    for (int turn = 0; turn < 2; turn++)
    {
        vec2 drawn = vec2(0.0);
        for (int i = from; i < from + WTR_WAVES; i++)
        {
            vec4 w = uWave[i];
            drawn += w.xy * (w.w * sin(dot(w.xy, q) + w.z) / dot(w.xy, w.xy));
        }
        q = p + drawn * sharp;
    }
    vec2 lean = vec2(0.0);
    float closer = 0.0;
    for (int i = from; i < from + WTR_WAVES; i++)
    {
        vec4 w = uWave[i];
        float at = dot(w.xy, q) + w.z;
        lean -= w.xy * (w.w * sin(at) * inversesqrt(dot(w.xy, w.xy)));
        closer += w.w * cos(at);
    }
    return lean / max(1.0 - sharp * closer, 0.3);
}

vec4 wtrWaves(vec2 texel)
{
    return vec4(wtrWaveSet(0, texel * uWaveSize), wtrWaveSet(WTR_WAVES, texel * uWaveSize));
}
