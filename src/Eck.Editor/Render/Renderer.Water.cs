using System.Diagnostics;
using System.Numerics;
using Eck.Core.Diagnostics;
using Eck.Core.Formats.Rfc;
using Eck.Core.Levels;
using Silk.NET.OpenGL;

namespace Eck.Editor.Render;

/// <summary>
/// The water of a level (0.9.72): its sheets are drawn by the shader of surfaces, but what lies on them — depth, waves, foam — every pixel asks <c>Water.glsl</c> for, by the map of the level's water
/// (<see cref="RenderWorld.Water"/>). The module paints the game's sheets by the same text.
/// </summary>
public sealed partial class Renderer
{
    private static readonly string WaterFragment = "#define WATER\n" + LitFragment.Replace("//<water>", WaterMap.Look).Replace("//<deep>", OpenAir.SkyText + OpenAir.DeepText);
    /// <summary>The pictures of its small waves for a moment (<see cref="WaterWaves"/>).</summary>
    private static readonly string WavesFragment = "uniform vec4 uWave[72];\nuniform float uWaveSize;\nout vec4 oWaves;\n" + WaterWaves.Text + "\nvoid main() { oWaves = wtrWaves(gl_FragCoord.xy); }\n";
    private readonly ShaderProgram _water, _waves;
    private readonly uint[] _wavePictures = new uint[2], _waveFrames = new uint[2];
    private uint _waterTex;
    private WaterMap? _waterMap;
    private static readonly RfcMaterial WaterLook = GroundWater.Material();

    /// <summary>How long the last map of the water took to come to the card, ms.</summary>
    public double LastWaterMap { get; private set; }

    /// <summary>The map of the water that is shown now lies on the card; false — there is none.</summary>
    private unsafe bool WaterReady(RenderWorld world)
    {
        if (world.Water is not { } map)
            return false;
        if (ReferenceEquals(map, _waterMap))
            return true;
        long start = Stopwatch.GetTimestamp();
        if (_waterTex == 0)
            _waterTex = _gl.GenTexture();
        _gl.ActiveTexture(TextureUnit.Texture0);
        _gl.BindTexture(TextureTarget.Texture2D, _waterTex);
        _gl.PixelStore(PixelStoreParameter.UnpackAlignment, 4);
        fixed (float* p = map.Samples)
            _gl.TexImage2D(TextureTarget.Texture2D, 0, InternalFormat.Rgba16f, (uint)map.Width, (uint)map.Height, 0, PixelFormat.Rgba, PixelType.Float, p);
        foreach (var (name, value) in new[]
                 {
                     (TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear), (TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear),
                     (TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge), (TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge),
                 })
            _gl.TexParameter(TextureTarget.Texture2D, name, value);
        _gl.BindTexture(TextureTarget.Texture2D, 0);
        _waterMap = map;
        LastWaterMap = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        return true;
    }

    private unsafe void MakeWaves()
    {
        for (int i = 0; i < 2; i++)
        {
            _wavePictures[i] = _gl.GenTexture();
            _gl.BindTexture(TextureTarget.Texture2D, _wavePictures[i]);
            _gl.TexImage2D(TextureTarget.Texture2D, 0, InternalFormat.Rgba16f, WaterWaves.Side, WaterWaves.Side, 0, PixelFormat.Rgba, PixelType.HalfFloat, null);
            _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.LinearMipmapLinear);
            _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
            _gl.GenerateMipmap(TextureTarget.Texture2D);
            _waveFrames[i] = _gl.GenFramebuffer();
            _gl.BindFramebuffer(FramebufferTarget.Framebuffer, _waveFrames[i]);
            _gl.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, TextureTarget.Texture2D, _wavePictures[i], 0);
            if (_gl.CheckFramebufferStatus(FramebufferTarget.Framebuffer) != GLEnum.FramebufferComplete)
                Log.Warn("render", "Рябь воды: видеокарта не рисует в картинку с дробными числами, вода будет гладкой");
        }
        _gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
        _gl.BindTexture(TextureTarget.Texture2D, 0);
    }

    /// <summary>The small waves as they are at this moment; what was being drawn into, and where, is put back.</summary>
    private unsafe void DrawWaves(double seconds)
    {
        var gl = _gl;
        int* view = stackalloc int[4];
        gl.GetInteger(GetPName.DrawFramebufferBinding, out int was);
        gl.GetInteger(GetPName.Viewport, view);
        bool blend = gl.IsEnabled(EnableCap.Blend), depth = gl.IsEnabled(EnableCap.DepthTest), cull = gl.IsEnabled(EnableCap.CullFace);
        gl.Disable(EnableCap.Blend);
        gl.Disable(EnableCap.DepthTest);
        gl.Disable(EnableCap.CullFace);
        _waves.Use();
        gl.BindVertexArray(_emptyVao);
        gl.Viewport(0, 0, WaterWaves.Side, WaterWaves.Side);
        gl.ActiveTexture(TextureUnit.Texture0);
        for (int i = 0; i < 2; i++)
        {
            float size = i == 0 ? WaterWaves.Ripples : WaterWaves.Swell;
            float[] sets = [.. WaterWaves.At(i == 0 ? WaterWaves.Sea : WaterWaves.Long, size, seconds), .. WaterWaves.At(i == 0 ? WaterWaves.Pool : [], size, seconds)];
            fixed (float* p = sets)
                gl.Uniform4(_waves.Location("uWave"), (uint)(sets.Length / 4), p);
            _waves.Set("uWaveSize", size / WaterWaves.Side);
            gl.BindFramebuffer(FramebufferTarget.Framebuffer, _waveFrames[i]);
            gl.DrawArrays(PrimitiveType.Triangles, 0, 3);
            gl.BindTexture(TextureTarget.Texture2D, _wavePictures[i]);
            gl.GenerateMipmap(TextureTarget.Texture2D);
        }
        gl.BindFramebuffer(FramebufferTarget.Framebuffer, (uint)was);
        gl.Viewport(view[0], view[1], (uint)view[2], (uint)view[3]);
        foreach (var (what, on) in new[] { (EnableCap.Blend, blend), (EnableCap.DepthTest, depth), (EnableCap.CullFace, cull) })
            if (on)
                gl.Enable(what);
        for (int i = 0; i < 2; i++)
        {
            gl.ActiveTexture(TextureUnit.Texture2 + i);
            gl.BindTexture(TextureTarget.Texture2D, _wavePictures[i]);
        }
        gl.ActiveTexture(TextureUnit.Texture0);
    }

    /// <summary>The sheets, over what lies under them.</summary>
    private int DrawWater(List<Gathering.Group> sheets, RenderWorld world, Camera camera)
    {
        if (sheets.Count == 0 || !WaterReady(world))
            return 0;
        var map = _waterMap!;
        var gl = _gl;
        int calls = 0;
        double seconds = _clock.Elapsed.TotalSeconds % 3600;
        DrawWaves(seconds);
        // (a parallel view has no eye the way through the water could be counted from)
        bool deep = !camera.Orthographic && CopyBehind();
        _water.Use();
        SetLens(camera, deep);
        gl.ActiveTexture(TextureUnit.Texture0);
        gl.BindTexture(TextureTarget.Texture2D, _waterTex);
        // (a sample lies on the middle of its texel)
        _water.Set("uWtrAt", new Vector4(map.Corner.X - WaterMap.Step / 2, map.Corner.Y - WaterMap.Step / 2, 1 / (map.Width * WaterMap.Step), 1 / (map.Height * WaterMap.Step)));
        _water.Set("uWtrTime", (float)seconds);
        // (as SunNow of eck_water.c)
        _water.Set("uWtrLight", world.Sky is { } sky ? Math.Clamp(Vector3.Dot(sky.Sun, new Vector3(0.3f, 0.6f, 0.1f)) / 3, 0, 1) : 0f);
        gl.BlendFunc(BlendingFactor.One, BlendingFactor.OneMinusSrcAlpha);
        gl.PolygonOffset(0f, 0f);
        Begin();
        foreach (var g in sheets)
            for (int n = 0; n < g.Surfaces.Length; n++)
                Add(g, n, g.Surfaces[n].Surface.Material, 0);
        Send(sort: false);
        for (int i = 0, to; i < _pieceCount; i = to)
            calls += Draw(i, to = RunFrom(i));
        gl.PolygonOffset(-1f, -64f);
        _lit.Use();
        _bound = null;
        return calls;
    }

    private void SetUpWater()
    {
        _water.Set("uWtrMap", 0);
        _water.Set("eckBackTex", BackUnit);
        _water.Set("eckDeepTex", DeepUnit);
        _water.Set("uWtrSmall", 2);
        _water.Set("uWtrSwell", 3);
        _water.Set("uWtrRipAt", Vector3.Zero);
        // (the shader of surfaces mirrors the sky by itself)
        _water.Set("uWtrEye", Vector4.Zero);
        // (the game's surface is 0.985 opaque at most, or it would be drawn among the walls; here nothing asks for that, and a bright bottom would be seen through the deep up to the edge of the level)
        _water.Set("uColor", Vector4.One);
        _water.Set("uSpec", new Vector4(Core.Models.Srgb.ToLinear(WaterLook.SpecularColor) * WaterLook.SpecularLevel, WaterLook.Gloss));
    }

    private void ForgetWater()
    {
        if (_waterTex != 0)
            _gl.DeleteTexture(_waterTex);
        (_waterTex, _waterMap) = (0, null);
    }
}
