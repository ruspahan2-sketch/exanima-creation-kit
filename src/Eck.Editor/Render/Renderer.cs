using System.Diagnostics;
using System.Numerics;
using System.Runtime.InteropServices;
using Eck.Core.Diagnostics;
using Silk.NET.OpenGL;

namespace Eck.Editor.Render;

/// <summary>
/// Draws a <see cref="RenderWorld"/> through a <see cref="Camera"/> into the view's framebuffer the way the game
/// draws its frame (work/research/r4/REPORT.md §3): point-light shadow cubes (redrawn only when the world changes),
/// a lit multisampled pass in linear light into an 8-bit sRGB target, helper lines, flame glows, then the game's
/// bloom and tone curve into an sRGB picture that is copied into the target. Models and textures are uploaded the
/// first time they are drawn, a few milliseconds per frame.
/// </summary>
public sealed partial class Renderer : IDisposable
{
    private const int ShadowSize = 512;
    private const float ShadowNear = 5f;
    private const int InstanceFloats = 20;

    private sealed class ShadowSlot
    {
        public uint Cube;
        public RenderLight? Light;
        public Vector3 Position;
        public float Range;
        public int Version = -1;
        /// <summary>Models in the light's reach were still waiting for upload when this shadow was drawn.</summary>
        public bool Incomplete;
        /// <summary><see cref="Renderer._uploads"/> when this shadow was drawn.</summary>
        public int Uploads;
    }

    private readonly GlDevice _device;
    private readonly GL _gl;
    private readonly Dictionary<CpuModel, GpuModel> _models = new();
    private readonly Dictionary<CpuTexture, uint> _textures = new();
    private readonly ShaderProgram _lit, _depth, _line, _glow, _flame, _copy, _bright, _blur, _post, _mask, _outline;
    private readonly ShadowSlot[] _shadows = new ShadowSlot[Shaders.MaxShadows];
    private readonly uint _instanceVbo, _lineVao, _lineVbo, _glowVao, _glowVbo, _emptyVao, _shadowFbo;
    private readonly uint _white, _flatNormal, _dummyCube;
    private float[] _instances = new float[InstanceFloats * 256];
    private uint _msaaFbo, _msaaColor, _msaaDepth, _resolveFbo, _resolveTex;
    // bloom (half size, then two quarter-size passes) and the finished picture
    private uint _halfFbo, _halfTex, _quarterFboA, _quarterTexA, _quarterFboB, _quarterTexB, _outFbo, _outTex;
    // the shapes of what is chosen (for their outline)
    private uint _maskFbo, _maskTex;
    private int _width, _height, _samples;
    /// <summary>Models uploaded so far: a shadow drawn while some were missing is drawn again once more arrive.</summary>
    private int _uploads;

    public Renderer(GlDevice device)
    {
        _device = device;
        _gl = device.Gl;
        _lit = ShaderProgram.Create(device, "lit", Shaders.LitVertex, LitFragment);
        _depth = ShaderProgram.Create(device, "depth", Shaders.DepthVertex, Shaders.DepthFragment);
        _line = ShaderProgram.Create(device, "line", Shaders.LineVertex, Shaders.LineFragment);
        _glow = ShaderProgram.Create(device, "glow", Shaders.GlowVertex, Shaders.GlowFragment);
        _flame = ShaderProgram.Create(device, "flame", Shaders.FlameVertex, Shaders.FlameFragment);
        _copy = ShaderProgram.Create(device, "copy", Shaders.CopyVertex, Shaders.CopyFragment);
        _bright = ShaderProgram.Create(device, "bloom-bright", Shaders.CopyVertex, Shaders.BrightFragment);
        _blur = ShaderProgram.Create(device, "bloom-blur", Shaders.CopyVertex, Shaders.BlurFragment);
        _post = ShaderProgram.Create(device, "post", Shaders.CopyVertex, Shaders.PostFragment);
        _mask = ShaderProgram.Create(device, "mask", Shaders.DepthVertex, Shaders.MaskFragment);
        _outline = ShaderProgram.Create(device, "outline", Shaders.CopyVertex, Shaders.OutlineFragment);
        _sky = ShaderProgram.Create(device, "sky", Shaders.CopyVertex, SkyFragment);
        _ground = ShaderProgram.Create(device, "ground", "#define GROUND\n" + Shaders.LitVertex, "#define GROUND\n" + LitFragment);
        _water = ShaderProgram.Create(device, "water", Shaders.LitVertex, WaterFragment);
        _waves = ShaderProgram.Create(device, "waves", Shaders.CopyVertex, WavesFragment);
        MakeWaves();
        unsafe
        {
            (_together, _atOnce, nint draw) = Abilities(device);
            _drawFrom = (delegate* unmanaged<uint, uint, uint, void*, uint, int, uint, void>)draw;
        }
        _instanceVbo = _gl.GenBuffer();
        _emptyVao = _gl.GenVertexArray();
        (_lineVao, _lineVbo) = MakeStream(7, [(0, 3, 0), (1, 4, 3)]);
        (_glowVao, _glowVbo) = MakeStream(9, [(0, 3, 0), (1, 4, 3), (2, 2, 7)]);
        _shadowFbo = _gl.GenFramebuffer();
        _white = Solid(255, 255, 255, 255);
        _flatNormal = Solid(128, 128, 255, 255);
        _dummyCube = MakeCube(1);
        for (int i = 0; i < _shadows.Length; i++)
            _shadows[i] = new ShadowSlot { Cube = MakeCube(ShadowSize) };
        foreach (var s in new[] { _lit, _water, _ground })
        {
            s.Use();
            for (int i = 0; i < Shaders.MaxShadows; i++)
                s.Set("uShadow" + i, 4 + i);
            s.Set("uSunShadow", SunUnit);
            s.Set("uAboveShadow", SunUnit + 1);
            s.Set("uWide", SunUnit + 2);
        }
        _water.Use();
        SetUpWater();
        _ground.Use();
        _ground.Set("uGroundColour", 0);
        _ground.Set("uGroundRelief", 1);
        _ground.Set("uColor", Vector4.One);
        _lit.Use();
        _lit.Set("uAlbedo", 0);
        _lit.Set("uNormalMap", 1);
        _lit.Set("uSpecMap", 2);
        _lit.Set("uHeightMap", 3);
        _lit.Set("uEmissiveMap", 4 + Shaders.MaxShadows);
        _depth.Use();
        _depth.Set("uAlbedo", 0);
        _copy.Use();
        _copy.Set("uTex", 0);
        _bright.Use();
        _bright.Set("uTex", 0);
        _blur.Use();
        _blur.Set("uTex", 0);
        _blur.Set("uWeights", BloomWeights());
        _post.Use();
        _post.Set("uTex", 0);
        _post.Set("uBloom", 1);
        _mask.Use();
        _mask.Set("uAlbedo", 0);
        _outline.Use();
        _outline.Set("uTex", 0);
        _gl.UseProgram(0);
    }

    /// <summary>Models still waiting for upload after the last frame (the view should draw another frame).</summary>
    public int PendingUploads { get; private set; }
    public int LastDrawCalls { get; private set; }
    public int LastVisibleItems { get; private set; }
    public int LastLights { get; private set; }
    public int LastShadowRedraws { get; private set; }
    /// <summary>Chosen items outlined in the last frame.</summary>
    public int LastOutlined { get; private set; }
    public double LastFrameMs { get; private set; }
    /// <summary>For a check: the time of a frame is what the card works at it too (it waits for the card).</summary>
    public bool WaitForCard { get; set; }
    /// <summary>For the same check: the parts of the last frame, milliseconds of the program's own work + of the card's.</summary>
    public string LastParts { get; private set; } = "";
    /// <summary>Thousands of triangles in the last frame, shadows with it.</summary>
    public long LastTriangles { get; private set; }
    /// <summary>And the whole of the card's work at it, ms.</summary>
    public double LastCardMs { get; private set; }
    private double _partAt;
    private readonly List<(string Name, double Own, uint Clock)> _parts = [];
    private readonly Queue<uint> _clocks = new();
    private uint _clockNow;

    /// <summary>A part of the frame is over (the card tells its time by itself: waiting for it takes longer than its work).</summary>
    private void Part(Stopwatch sw, string name)
    {
        if (!WaitForCard)
            return;
        double own = sw.Elapsed.TotalMilliseconds;
        if (_clockNow != 0)
            _gl.EndQuery(QueryTarget.TimeElapsed);
        if (name.Length > 0)
            _parts.Add((name, own - _partAt, _clockNow));
        _clockNow = name == LastPart ? 0 : _clocks.Count > 0 ? _clocks.Dequeue() : _gl.GenQuery();
        if (_clockNow != 0)
            _gl.BeginQuery(QueryTarget.TimeElapsed, _clockNow);
        _partAt = sw.Elapsed.TotalMilliseconds;
    }

    private const string LastPart = "вывод";

    private void Report()
    {
        LastParts = "";
        LastCardMs = 0;
        foreach (var (name, own, clock) in _parts)
        {
            _gl.GetQueryObject(clock, QueryObjectParameterName.Result, out uint ns);
            _clocks.Enqueue(clock);
            LastCardMs += ns / 1e6;
            LastParts += FormattableString.Invariant($"{name} {own:0.0}+{ns / 1e6:0.0}, ");
        }
        _parts.Clear();
    }
    /// <summary>Flip of the normal maps' green channel (the game's convention is not checked yet).</summary>
    public float NormalY { get; set; } = 1f;

    /// <summary>The world has live flames: the view keeps drawing frames so they move.</summary>
    public bool Animated { get; private set; }

    private readonly Stopwatch _clock = Stopwatch.StartNew();

    /// <summary>The share of each light that stands in for the game's voxel light volume (not ported; fitted by eye to game pictures).</summary>
    public static float GiShare { get; set; } = 0.06f;
    /// <summary>How far that share reaches: (1 − reach·d/range)² (fitted with <see cref="GiShare"/>).</summary>
    public static float GiReach { get; set; } = 1.6f;
    /// <summary>Weight of a faint long tail of each light's share, (1 − 0.3·d/range)² (fitted).</summary>
    public static float GiTail { get; set; } = 0.012f;

    /// <summary>Light colour scale of the game's light uniform (r4 §4.2).</summary>
    private const float TwoOverPi = 0.63661977f;

    private sealed class FireFlicker
    {
        public float Flick, Velocity;
        public double Next;
        public uint Seed;
    }

    private readonly Dictionary<RenderLight, FireFlicker> _flicker = new();

    /// <summary>
    /// A fire's light, as the game ticks it (FUN_1000f5040): a random walk of "flick" in about −1…1, the light at
    /// (flick × 0.05 + 1) × its intensity. The tick rate and the walk's "rate" are not read from the game
    /// (30 ticks a second and 0.3 here).
    /// </summary>
    private float Flicker(RenderLight light, double time)
    {
        if (!_flicker.TryGetValue(light, out var f))
        {
            _flicker[light] = f = new FireFlicker { Seed = (uint)light.GetHashCode() | 1, Next = time };
        }
        const float rate = 0.3f;
        float Rnd()
        {
            f.Seed = f.Seed * 0x8088405 + 1;
            return f.Seed / 4294967296f;
        }
        for (int guard = 0; f.Next <= time && guard < 30; guard++, f.Next += 1.0 / 30)
        {
            if (f.Flick > 1 || f.Velocity > 1) f.Velocity -= rate * Rnd();
            else if (f.Flick < -1 || f.Velocity < -1) f.Velocity += rate * Rnd();
            else f.Velocity += (1 + rate) * (Rnd() - 0.5f);
            f.Flick += f.Velocity * 0.3f * Rnd();
        }
        if (f.Next < time)
            f.Next = time;
        return f.Flick * 0.05f + 1f;
    }

    /// <summary>The game's bloom kernel (FUN_100201c10, n = 16): 17 weights, the first 16 uploaded.</summary>
    private static float[] BloomWeights()
    {
        const int n = 16, m = n + 1;
        var w = new float[m];
        float sum = 0;
        for (int i = 0; i < m; i++)
        {
            float a = (3f * m - i) / (3f * m) - 0.4375f;
            w[i] = a * a * 24f;
            sum += i == 0 ? w[i] : 2 * w[i];
        }
        float gain = 1f + 0.016f * n;
        return w.Take(16).Select(x => x / sum * gain).ToArray();
    }

    // ---------------------------------------------------------------- frame

    /// <summary>
    /// Draws a frame into <paramref name="targetFb"/>; a negative target keeps the picture inside the renderer
    /// (thumbnails read it back with <see cref="Capture"/>).
    /// </summary>
    public void Render(RenderWorld world, Camera camera, int targetFb, int width, int height, int samples = 4)
    {
        var sw = Stopwatch.StartNew();
        _partAt = 0;
        Part(sw, "");
        width = Math.Max(1, width);
        height = Math.Max(1, height);
        EnsureTargets(width, height, Math.Clamp(samples, 1, _device.MaxSamples));
        if (_order.Count + _looks.Count > 50_000)
            ForgetNumbers();
        _triangles = 0;
        DropRetired(world);
        Upload(world, budgetMs: 14);
        if (PendingUploads == 0)
            PaintNear(camera.Eye);
        Part(sw, "новое");

        float aspect = width / (float)height;
        var viewProj = camera.ViewProjection(aspect);
        var planes = FrustumPlanes(viewProj);

        // choose lights: the ones nearest to where the camera looks
        var focus = camera.Orthographic ? camera.Pivot : camera.Position + camera.Forward * 600f;
        var lights = world.Lights
            .Where(l => l.Intensity > 0 && l.Range > 1)
            .OrderBy(l => Vector3.Distance(l.Position, focus) - ShadowReach(l))
            .Take(Shaders.MaxLights)
            .ToList();
        LastLights = lights.Count;
        // forget the flicker of lights gone with an earlier scene
        if (_flicker.Count > world.Lights.Count)
        {
            var live = new HashSet<RenderLight>(world.Lights);
            foreach (var gone in _flicker.Keys.Where(l => !live.Contains(l)).ToList())
                _flicker.Remove(gone);
        }
        var shadowed = lights.Where(l => l.CastShadows).Take(Shaders.MaxShadows).ToList();
        LastShadowRedraws = UpdateShadows(world, shadowed);
        Part(sw, "тени ламп");
        LastShadowRedraws += UpdateSun(world, camera);
        Part(sw, "тени солнца");

        // main pass: linear light into the sRGB target (desktop GL converts only when told to; GLES always does)
        var gl = _gl;
        if (!_device.IsEs)
            gl.Enable(EnableCap.FramebufferSrgb);
        gl.BindFramebuffer(FramebufferTarget.Framebuffer, _msaaFbo);
        gl.Viewport(0, 0, (uint)width, (uint)height);
        var bg = world.Background;
        gl.ClearColor(bg.X, bg.Y, bg.Z, 1f);
        gl.DepthMask(true);
        gl.Clear(ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit);
        gl.Enable(EnableCap.DepthTest);
        gl.DepthFunc(DepthFunction.Lequal);
        gl.Disable(EnableCap.CullFace);
        _culling = false;
        gl.Disable(EnableCap.Blend);
        SetAir(world, camera);
        DrawSky(world, camera, viewProj);

        Part(sw, "небо");
        // (under a sky the game takes the indirect light for less shut in: ambient.glsl, Env.Outdoor)
        float outdoors = world.Sky != null ? OutdoorGi : 1;
        var lightPos = new Vector4[Shaders.MaxLights];
        var lightColor = new Vector4[Shaders.MaxLights];
        var lightGi = new Vector4[Shaders.MaxLights];
        var lightShape = new Vector4[Shaders.MaxLights];
        var shadowFar = new float[8] { 1, 1, 1, 1, 1, 1, 1, 1 };
        double now = _clock.Elapsed.TotalSeconds;
        for (int i = 0; i < lights.Count; i++)
        {
            var l = lights[i];
            int slot = Array.FindIndex(_shadows, s => s.Light == l);
            lightPos[i] = new Vector4(l.Position, l.Range);
            float flicker = l.Flame ? Flicker(l, now) : 1f;
            // the game's light uniform: linear colour × intensity × 2/π (r4 §4.2)
            lightColor[i] = new Vector4(l.Color * (l.Intensity * flicker * TwoOverPi), slot + 1);
            lightGi[i] = new Vector4(l.Color * (l.Intensity * l.GiFactor * flicker * GiShare * outdoors), (1f + l.Softness) * 0.005f);
            lightShape[i] = new Vector4(l.Shape, 0f);
            if (slot >= 0)
                shadowFar[slot] = ShadowReach(l);
        }
        for (int i = 0; i < Shaders.MaxShadows; i++)
        {
            gl.ActiveTexture(TextureUnit.Texture4 + i);
            gl.BindTexture(TextureTarget.TextureCubeMap, _shadows[i].Light != null ? _shadows[i].Cube : _dummyCube);
        }

        var sight = new Sight(camera, height, world.Sky is { } air && !camera.Orthographic ? _air.Eye.W > 0.5f ? _air.Gone(camera.Eye.Y - _air.Shine.W) : FarOf(world, air) : float.MaxValue);
        var seen = _scene.Of(world, item => !item.Faded && InFrustum(planes, item.WorldBounds) ? sight.LevelOf(item) : -1);
        LastVisibleItems = seen.Sum(g => g.Count);
        Place(seen);

        // the same light for the ground and for all that stands on it
        var programs = new List<ShaderProgram>(3);
        if (seen.Exists(g => g.Model.Ground != null))
            programs.Add(_ground);
        if (world.Water != null && seen.Exists(g => g.Model.IsWater))
            programs.Add(_water);
        programs.Add(_lit);
        foreach (var s in programs)
        {
            s.Use();
            s.Set("uViewProj", viewProj);
            s.Set("uCamPos", camera.Eye);
            s.Set("uAmbient", world.Ambient);
            s.Set("uGiBase", world.IndirectBase * outdoors);
            s.Set("uGiReach", GiReach);
            s.Set("uGiTail", GiTail);
            s.Set("uFaint", world.Sky is { } day ? 0.002f * Math.Clamp(day.Above.Y + day.Sun.Y, 0, 1) : 0f);
            s.Set("uExposure", world.Exposure);
            s.Set("uNormalY", NormalY);
            s.Set("uShadowNear", ShadowNear);
            s.Set("uLightCount", lights.Count);
            s.Set("uLightPos", lightPos);
            s.Set("uLightColor", lightColor);
            s.Set("uLightGi", lightGi);
            s.Set("uLightShape", lightShape);
            s.Set("uShadowFarA", new Vector4(shadowFar[0], shadowFar[1], shadowFar[2], shadowFar[3]));
            s.Set("uShadowFarB", new Vector4(shadowFar[4], shadowFar[5], shadowFar[6], shadowFar[7]));
            SetSun(s, world, camera);
            SetAir(s);
        }

        // the cut plane: normal = the camera's forward on the ground, through the character (a little towards the camera)
        var fwd = new Vector2(camera.Forward.X, camera.Forward.Z);
        bool cut = world.CutPoint.HasValue && fwd.LengthSquared() > 1e-4f;
        if (cut)
        {
            fwd = Vector2.Normalize(fwd);
            var at = world.CutPoint!.Value;
            float offset = fwd.X * at.X + fwd.Y * at.Z - 120f;
            _lit.Set("uCut", new Vector4(fwd.X, fwd.Y, offset, world.CutHeight));
        }
        Part(sw, "отбор");
        int calls = 0;
        var transparent = new List<Gathering.Group>();
        var sheets = new List<Gathering.Group>();
        var ground = new List<Gathering.Group>();
        // the things first, by their materials, then the ground: much of it lies under them
        Begin();
        foreach (var g in seen)
        {
            if (g.Gpu == null)
                continue;
            if (g.Model.Ground != null)
            {
                ground.Add(g);
                continue;
            }
            if (g.Model.IsWater)
            {
                sheets.Add(g);
                continue;
            }
            bool walls = cut && g.Any.Layer == "walls", hasTransparent = false;
            for (int n = 0; n < g.Surfaces.Length; n++)
            {
                var file = g.Surfaces[n].Surface.Material;
                if (file.Hidden)
                    continue;
                if (file.Transparent)
                {
                    hasTransparent = true;
                    continue;
                }
                bool own = g.Floor == null || !file.WorldUv;
                var m = !own ? g.Floor! : g.Own != null && string.Equals(file.Name, g.Own.Name, StringComparison.OrdinalIgnoreCase) ? g.Own : file;
                Add(g, n, m, (long)LookOf(m) << 3 | (own ? 0L : 4) | (walls ? 2L : 0) | (file.AlphaTest ? 1L : 0));
            }
            if (hasTransparent)
                transparent.Add(g);
        }
        Send(sort: true);
        SetCulling(true);
        if (!cut)
            LayDepth(viewProj);
        _bound = null;
        int cutOn = -1;
        for (int i = 0, to; i < _pieceCount; i = to)
        {
            to = RunFrom(i);
            long setting = _keys[i] >> 24;
            if (cutOn != (int)(setting >> 1 & 1))
                _lit.Set("uCutOn", cutOn = (int)(setting >> 1 & 1));
            SetCulling((setting & 1) == 0);
            BindMaterial(_pieces[i].Material, (setting & 4) != 0);
            calls += Draw(i, to);
        }
        Part(sw, "вещи");
        SetCulling(true);
        foreach (var tiles in ground.GroupBy(g => g.Model.Ground!))
        {
            UseGround(tiles.Key);
            Begin();
            foreach (var g in tiles)
                for (int n = 0; n < g.Surfaces.Length; n++)
                    Add(g, n, g.Surfaces[n].Surface.Material, 0);
            Send(sort: true);
            for (int i = 0, to; i < _pieceCount; i = to)
                calls += Draw(i, to = RunFrom(i));
            _lit.Use();
        }
        _bound = null;
        SetCulling(false);
        Part(sw, "земля");
        // stains lie on the opaque surfaces: hair goes over them, the farther head first
        if (transparent.Count > 1)
            transparent = transparent.OrderBy(t => t.Hair ? 1 : 0).ThenByDescending(t => t.Hair ? Vector3.DistanceSquared(t.Any.WorldBounds.Min, camera.Eye) : 0f).ToList();
        if (transparent.Count > 0 || sheets.Count > 0)
        {
            gl.Enable(EnableCap.Blend);
            gl.DepthMask(false);
            // the game draws decals and blended surfaces with its projection's z pulled 2e-5 towards the eye (r4 §2);
            // a polygon offset stands in for it, so stains lying on walls and floors do not flicker
            gl.Enable(EnableCap.PolygonOffsetFill);
            gl.PolygonOffset(-1f, -64f);
            // water lies over the stains of its bottom, hair is over the water
            int painted = 0;
            foreach (bool hair in new[] { false, true })
            {
                Begin();
                _over.Clear();
                foreach (var g in transparent)
                {
                    if (g.Hair != hair)
                        continue;
                    // grass thins out with the distance: the tall tufts lie last in the list
                    int skip = 0;
                    if (g.Model.Plants)
                    {
                        skip = g.Model.Indices.Length - (int)(g.Model.Indices.Length / 3 * sight.Grass(g.Any.Ball)) * 3;
                        if (skip >= g.Model.Indices.Length)
                            continue;
                    }
                    bool walls = cut && g.Any.Layer == "walls";
                    for (int n = 0; n < g.Surfaces.Length; n++)
                    {
                        var file = g.Surfaces[n].Surface.Material;
                        if (!file.Transparent || file.Hidden)
                            continue;
                        var m = g.Own != null && string.Equals(file.Name, g.Own.Name, StringComparison.OrdinalIgnoreCase) ? g.Own : file;
                        // (a head of hair is drawn whole before the next one)
                        if (m.Hair)
                            _over[_pieceCount] = painted > 0 ? WaterOver(g, world) : default;
                        Add(g, n, m, (m.Hair ? (long)(_pieceCount + 1) << 21 : 0) | (long)LookOf(m) << 1 | (walls ? 1L : 0), skip);
                    }
                }
                Send(sort: false);
                for (int i = 0, to; i < _pieceCount; i = to)
                {
                    to = RunFrom(i);
                    var m = _pieces[i].Material;
                    // the game's factors; opacity masks: source alpha, one − source alpha (for a dark mask the
                    // same as the game's one, one − alpha)
                    var (src, dst) = m.Blend ?? ((int)BlendingFactor.SrcAlpha, (int)BlendingFactor.OneMinusSrcAlpha);
                    gl.BlendFunc((BlendingFactor)src, (BlendingFactor)dst);
                    // the cut is per batch: without this the last opaque batch's choice would carry over
                    _lit.Set("uCutOn", (int)(_keys[i] >> 24 & 1));
                    BindMaterial(m);
                    if (m.Hair)
                    {
                        _lit.Set("eckOver", _over.GetValueOrDefault(i));
                        // strands are seen from both sides: the far side of the shell first, then the near one
                        gl.Enable(EnableCap.CullFace);
                        gl.FrontFace(FrontFaceDirection.Ccw);
                        gl.CullFace(TriangleFace.Front);
                        calls += Draw(i, to);
                        gl.CullFace(TriangleFace.Back);
                        calls += Draw(i, to);
                        gl.Disable(EnableCap.CullFace);
                    }
                    else if (m.Unlit)
                    {
                        // the glass of a lamp lies on nothing, and one side of it is seen (compared with the game)
                        gl.PolygonOffset(0f, 0f);
                        SetCulling(true);
                        calls += Draw(i, to);
                        SetCulling(false);
                        gl.PolygonOffset(-1f, -64f);
                    }
                    else
                        calls += Draw(i, to);
                }
                if (!hair)
                    calls += painted = DrawWater(sheets, world, camera);
            }
            gl.Disable(EnableCap.PolygonOffsetFill);
            gl.DepthMask(true);
            gl.Disable(EnableCap.Blend);
        }
        LastDrawCalls = calls;
        LastTriangles = _triangles / 1000;
        Part(sw, "прозрачное и вода");

        DrawGlows(world, camera, viewProj);
        DrawRain(world, camera, viewProj);
        DrawLines(world, viewProj);

        // resolve, the game's post-process, then copy into the view
        gl.BindVertexArray(0);
        if (_samples > 1)
        {
            gl.BindFramebuffer(FramebufferTarget.ReadFramebuffer, _msaaFbo);
            gl.BindFramebuffer(FramebufferTarget.DrawFramebuffer, _resolveFbo);
            gl.BlitFramebuffer(0, 0, width, height, 0, 0, width, height, ClearBufferMask.ColorBufferBit, BlitFramebufferFilter.Nearest);
        }
        Part(sw, "огни");
        PostProcess(world.Bloom);
        Part(sw, "обработка");
        DrawOutline(world, viewProj, planes);
        if (!_device.IsEs)
            gl.Disable(EnableCap.FramebufferSrgb);
        if (targetFb < 0)
        {
            // an off-screen picture (a thumbnail): it stays in the output target for Capture
            gl.UseProgram(0);
            if (WaitForCard)
                gl.Finish();
            LastFrameMs = sw.Elapsed.TotalMilliseconds;
            return;
        }
        gl.BindFramebuffer(FramebufferTarget.Framebuffer, (uint)targetFb);
        gl.Viewport(0, 0, (uint)width, (uint)height);
        gl.Disable(EnableCap.DepthTest);
        gl.Disable(EnableCap.Blend);
        _copy.Use();
        gl.ActiveTexture(TextureUnit.Texture0);
        gl.BindTexture(TextureTarget.Texture2D, _outTex);
        gl.BindVertexArray(_emptyVao);
        gl.DrawArrays(PrimitiveType.Triangles, 0, 3);
        gl.BindVertexArray(0);
        gl.UseProgram(0);
        gl.Enable(EnableCap.DepthTest);
        Part(sw, LastPart);
        LastFrameMs = sw.Elapsed.TotalMilliseconds;
        if (WaitForCard)
            Report();
    }

    /// <summary>
    /// The game's post-process (r4 §3.6): bloom bright pass at half size, the 16-tap blur in x and y at quarter size,
    /// then the tone curve and the screen blend with the bloom into the output picture (sRGB-encoded bytes).
    /// </summary>
    private void PostProcess(bool bloom)
    {
        var gl = _gl;
        gl.Disable(EnableCap.DepthTest);
        gl.Disable(EnableCap.Blend);
        gl.Disable(EnableCap.CullFace);
        _culling = false;
        gl.BindVertexArray(_emptyVao);
        int hw = Math.Max(1, _width / 2), hh = Math.Max(1, _height / 2);
        int qw = Math.Max(1, _width / 4), qh = Math.Max(1, _height / 4);
        if (bloom)
        {
            gl.ActiveTexture(TextureUnit.Texture0);
            gl.BindFramebuffer(FramebufferTarget.Framebuffer, _halfFbo);
            gl.Viewport(0, 0, (uint)hw, (uint)hh);
            _bright.Use();
            gl.BindTexture(TextureTarget.Texture2D, _resolveTex);
            gl.DrawArrays(PrimitiveType.Triangles, 0, 3);

            _blur.Use();
            gl.BindFramebuffer(FramebufferTarget.Framebuffer, _quarterFboA);
            gl.Viewport(0, 0, (uint)qw, (uint)qh);
            _blur.Set("uStep", new Vector2(2f / hw, 0));
            gl.BindTexture(TextureTarget.Texture2D, _halfTex);
            gl.DrawArrays(PrimitiveType.Triangles, 0, 3);

            gl.BindFramebuffer(FramebufferTarget.Framebuffer, _quarterFboB);
            _blur.Set("uStep", new Vector2(0, 2f / hh));
            gl.BindTexture(TextureTarget.Texture2D, _quarterTexA);
            gl.DrawArrays(PrimitiveType.Triangles, 0, 3);
        }

        gl.BindFramebuffer(FramebufferTarget.Framebuffer, _outFbo);
        gl.Viewport(0, 0, (uint)_width, (uint)_height);
        _post.Use();
        _post.Set("uBloomOn", bloom ? 1f : 0f);
        gl.ActiveTexture(TextureUnit.Texture1);
        gl.BindTexture(TextureTarget.Texture2D, _quarterTexB);
        gl.ActiveTexture(TextureUnit.Texture0);
        gl.BindTexture(TextureTarget.Texture2D, _resolveTex);
        gl.DrawArrays(PrimitiveType.Triangles, 0, 3);
        gl.BindVertexArray(0);
        gl.Enable(EnableCap.DepthTest);
    }

    /// <summary>
    /// What is chosen (<see cref="RenderItem.Tint"/>.W) gets an orange outline over the finished picture, seen through
    /// what stands before it — as in Blender. The object itself keeps its look: a colour laid over it hid dark ones
    /// under a solid orange shape (0.9.45).
    /// </summary>
    private void DrawOutline(RenderWorld world, Matrix4x4 viewProj, Vector4[] planes)
    {
        var batches = _scene.Of(world, item => item.Tint.W > 0 && InFrustum(planes, item.WorldBounds) ? 0 : -1);
        LastOutlined = batches.Sum(b => b.Count);
        if (batches.Count == 0)
            return;
        Place(batches);
        Begin();
        foreach (var g in batches)
            for (int n = 0; g.Gpu != null && g.Model.Ground == null && n < g.Surfaces.Length; n++)
                if (g.Surfaces[n].Surface.Material is { Hidden: false } m)
                    Add(g, n, m, (m.AlphaTest || m.Hair) && m.Albedo != null ? NumberOf(m.Albedo) : 0);
        Send(sort: true);
        var gl = _gl;
        gl.BindFramebuffer(FramebufferTarget.Framebuffer, _maskFbo);
        gl.Viewport(0, 0, (uint)_width, (uint)_height);
        gl.ClearColor(0, 0, 0, 0);
        gl.Clear(ClearBufferMask.ColorBufferBit);
        gl.Disable(EnableCap.DepthTest);
        gl.Disable(EnableCap.Blend);
        SetCulling(false);
        _mask.Use();
        _mask.Set("uViewProj", viewProj);
        for (int i = 0, to; i < _pieceCount; i = to)
        {
            to = RunFrom(i);
            bool holes = _keys[i] >> 24 != 0;
            _mask.Set("uAlphaTest", holes ? 1 : 0);
            if (holes)
            {
                gl.ActiveTexture(TextureUnit.Texture0);
                gl.BindTexture(TextureTarget.Texture2D, TextureOf(_pieces[i].Material.Albedo!));
            }
            Draw(i, to);
        }
        gl.BindFramebuffer(FramebufferTarget.Framebuffer, _outFbo);
        gl.Enable(EnableCap.Blend);
        gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
        // the picture's own alpha stays 1
        gl.ColorMask(true, true, true, false);
        _outline.Use();
        _outline.Set("uPixel", new Vector2(1f / _width, 1f / _height));
        gl.ActiveTexture(TextureUnit.Texture0);
        gl.BindTexture(TextureTarget.Texture2D, _maskTex);
        gl.BindVertexArray(_emptyVao);
        gl.DrawArrays(PrimitiveType.Triangles, 0, 3);
        gl.BindVertexArray(0);
        gl.ColorMask(true, true, true, true);
        gl.Disable(EnableCap.Blend);
        gl.Enable(EnableCap.DepthTest);
    }

    /// <summary>The last frame as RGBA rows top-down (for screenshots).</summary>
    public unsafe (int Width, int Height, byte[] Rgba) Capture()
    {
        var data = new byte[_width * _height * 4];
        _gl.BindFramebuffer(FramebufferTarget.Framebuffer, _outFbo);
        fixed (byte* p = data)
            _gl.ReadPixels(0, 0, (uint)_width, (uint)_height, PixelFormat.Rgba, PixelType.UnsignedByte, p);
        _gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
        var flipped = new byte[data.Length];
        int row = _width * 4;
        for (int y = 0; y < _height; y++)
            System.Buffer.BlockCopy(data, y * row, flipped, (_height - 1 - y) * row, row);
        return (_width, _height, flipped);
    }

    // ---------------------------------------------------------------- batches

    private bool _culling;

    /// <summary>Solid surfaces are drawn from their front side only (counter-clockwise, as the game stores them).</summary>
    private void SetCulling(bool on)
    {
        if (on == _culling)
            return;
        _culling = on;
        if (on)
        {
            _gl.Enable(EnableCap.CullFace);
            _gl.CullFace(TriangleFace.Back);
            _gl.FrontFace(FrontFaceDirection.Ccw);
        }
        else
        {
            _gl.Disable(EnableCap.CullFace);
        }
    }

    private void BindMaterial(CpuMaterial m, bool worldUv = false)
    {
        // (a picture that is painted for somebody comes when it is ready)
        if (ReferenceEquals(m, _bound) && worldUv == _boundWorld && m.Albedo?.Paint == null)
            return;
        (_bound, _boundWorld) = (m, worldUv);
        int flags = 0;
        uint albedo = m.Albedo != null ? TextureOf(m.Albedo) : 0;
        uint normal = m.Normal != null ? TextureOf(m.Normal) : 0;
        uint spec = m.Specular != null ? TextureOf(m.Specular) : 0;
        uint height = m.Height != null ? TextureOf(m.Height) : 0;
        if (albedo != 0) flags |= Shaders.FlagAlbedo;
        if (normal != 0) flags |= Shaders.FlagNormal;
        if (spec != 0) flags |= Shaders.FlagSpecular;
        if (m.AlphaTest) flags |= Shaders.FlagAlphaTest;
        if (m.OpacityOnly) flags |= Shaders.FlagOpacityOnly;
        if (m.WorldUv || worldUv) flags |= Shaders.FlagWorldUv;
        if (m.Dyed && albedo != 0) flags |= Shaders.FlagDyed;
        if (spec != 0 && m.GlossMap) flags = (flags & ~Shaders.FlagSpecular) | Shaders.FlagGlossMap;
        if (height != 0 && normal != 0) flags |= Shaders.FlagHeight | (m.ReliefShadow ? Shaders.FlagReliefShadow : 0);
        if (m.Unlit) flags |= Shaders.FlagUnlit;
        if (m.Plant) flags |= Shaders.FlagPlant;
        if (m.Hair) flags |= Shaders.FlagHair;
        else if (m.Subsurface != Vector3.Zero) flags |= Shaders.FlagSkin;
        _gl.ActiveTexture(TextureUnit.Texture0);
        _gl.BindTexture(TextureTarget.Texture2D, albedo != 0 ? albedo : _white);
        _gl.ActiveTexture(TextureUnit.Texture1);
        _gl.BindTexture(TextureTarget.Texture2D, normal != 0 ? normal : _flatNormal);
        _gl.ActiveTexture(TextureUnit.Texture2);
        _gl.BindTexture(TextureTarget.Texture2D, spec != 0 ? spec : _white);
        _gl.ActiveTexture(TextureUnit.Texture3);
        _gl.BindTexture(TextureTarget.Texture2D, height != 0 ? height : _white);
        uint emissive = m.Emissive != null ? TextureOf(m.Emissive) : 0;
        _gl.ActiveTexture(TextureUnit.Texture4 + Shaders.MaxShadows);
        _gl.BindTexture(TextureTarget.Texture2D, emissive != 0 ? emissive : _white);
        _lit.Set("uEmissive", new Vector4(m.EmissiveColor, emissive != 0 ? 1f : 0f));
        _lit.Set("uFlags", flags);
        _lit.Set("uRelief", new Vector4(m.HeightScale, m.ReliefStep, m.ReliefLift, 0f));
        _lit.Set("uThickness", MathF.Max(m.Thickness, 0.01f));
        _lit.Set("uSss", new Vector4(m.Subsurface, m.SubsurfaceLevel));
        _lit.Set("uColor", m.LinearColor);
        _lit.Set("uSpec", new Vector4(m.F0, m.Gloss));
    }

    // ---------------------------------------------------------------- shadows

    private static readonly (Vector3 Dir, Vector3 Up)[] CubeFaces =
    [
        (Vector3.UnitX, -Vector3.UnitY), (-Vector3.UnitX, -Vector3.UnitY),
        (Vector3.UnitY, Vector3.UnitZ), (-Vector3.UnitY, -Vector3.UnitZ),
        (Vector3.UnitZ, -Vector3.UnitY), (-Vector3.UnitZ, -Vector3.UnitY),
    ];

    private int UpdateShadows(RenderWorld world, List<RenderLight> lights)
    {
        // keep lights in the slots they already have, free the rest
        foreach (var slot in _shadows)
            if (slot.Light != null && !lights.Contains(slot.Light))
                slot.Light = null;
        foreach (var l in lights)
        {
            if (_shadows.Any(s => s.Light == l))
                continue;
            var free = _shadows.FirstOrDefault(s => s.Light == null);
            if (free == null)
                break;
            free.Light = l;
            free.Version = -1;
        }
        int redraws = 0;
        foreach (var slot in _shadows)
        {
            var l = slot.Light;
            if (l == null)
                continue;
            if (slot.Version == world.Version && slot.Position == l.Position && slot.Range == ShadowReach(l)
                && !(slot.Incomplete && slot.Uploads != _uploads))
                continue;
            slot.Incomplete = RenderShadow(world, slot, l);
            slot.Uploads = _uploads;
            slot.Version = world.Version;
            slot.Position = l.Position;
            slot.Range = ShadowReach(l);
            redraws++;
        }
        return redraws;
    }

    /// <summary>The game's falloff max(1 − 0.8·d/range, 0)⁴ ends at 1.25 × range: shadows must reach that far.</summary>
    private static float ShadowReach(RenderLight l) => l.Range * 1.25f;

    /// <summary>Draws a light's shadow cube; true when some models in its reach are not uploaded yet (drawn without them).</summary>
    private unsafe bool RenderShadow(RenderWorld world, ShadowSlot slot, RenderLight light)
    {
        var gl = _gl;
        float reach = ShadowReach(light);
        var proj = Camera.Perspective(MathF.PI / 2f, 1f, ShadowNear, reach);
        bool incomplete = GatherShadows(_scene.Of(world, item => item.CastShadows && light.Clear?.Contains(item) != true && SphereBox(light.Position, reach, item.WorldBounds)
            ? Coarse.LevelFor(item.Ball.W * (ShadowSize / 2) / MathF.Max(1, Vector3.Distance(new Vector3(item.Ball.X, item.Ball.Y, item.Ball.Z), light.Position) - item.Ball.W)) : -1), grass: true);
        gl.BindFramebuffer(FramebufferTarget.Framebuffer, _shadowFbo);
        var none = DrawBufferMode.None;
        gl.DrawBuffers(1, &none);
        gl.ReadBuffer(ReadBufferMode.None);
        gl.Viewport(0, 0, ShadowSize, ShadowSize);
        gl.Enable(EnableCap.DepthTest);
        gl.DepthMask(true);
        gl.Disable(EnableCap.CullFace);
        _culling = false;
        gl.Disable(EnableCap.Blend);
        gl.Enable(EnableCap.PolygonOffsetFill);
        gl.PolygonOffset(1.5f, 3f);
        _depth.Use();
        for (int f = 0; f < 6; f++)
        {
            gl.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthAttachment,
                TextureTarget.TextureCubeMapPositiveX + f, slot.Cube, 0);
            gl.Clear(ClearBufferMask.DepthBufferBit);
            var (dir, up) = CubeFaces[f];
            var view = Matrix4x4.CreateLookAt(light.Position, light.Position + dir, up);
            _depth.Set("uViewProj", view * proj);
            DrawShadows(oneSided: false);
        }
        gl.Disable(EnableCap.PolygonOffsetFill);
        gl.BindVertexArray(0);
        gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
        return incomplete;
    }

    // ---------------------------------------------------------------- helpers: lines, glows

    private void DrawLines(RenderWorld world, Matrix4x4 viewProj)
    {
        DrawLineSet(world.WalkLines.Concat(world.Lines).Concat(world.ToolLines), world.WalkLines.Count + world.Lines.Count + world.ToolLines.Count, viewProj);
        int over = world.OverlayLines.Count + world.LiveLines.Count;
        if (over == 0)
            return;
        // marks seen through the models (the physics of the chosen object, the player of the running game)
        _gl.Disable(EnableCap.DepthTest);
        DrawLineSet(world.OverlayLines.Concat(world.LiveLines), over, viewProj);
        _gl.Enable(EnableCap.DepthTest);
    }

    /// <summary><paramref name="add"/> — they add their light to what is behind them (drops of rain); else they lie over it.</summary>
    private unsafe void DrawLineSet(IEnumerable<(Vector3 A, Vector3 B, Vector4 Color)> lines, int count, Matrix4x4 viewProj, bool add = false)
    {
        if (count == 0)
            return;
        var data = new float[count * 14];
        int o = 0;
        foreach (var (a, b, c) in lines)
        {
            foreach (var p in (ReadOnlySpan<Vector3>)[a, b])
            {
                data[o++] = p.X; data[o++] = p.Y; data[o++] = p.Z;
                data[o++] = c.X; data[o++] = c.Y; data[o++] = c.Z; data[o++] = c.W;
            }
        }
        _gl.Enable(EnableCap.Blend);
        _gl.BlendFunc(BlendingFactor.SrcAlpha, add ? BlendingFactor.One : BlendingFactor.OneMinusSrcAlpha);
        _gl.DepthMask(false);
        _line.Use();
        _line.Set("uViewProj", viewProj);
        _gl.BindVertexArray(_lineVao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _lineVbo);
        fixed (float* p = data)
            _gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(data.Length * sizeof(float)), p, BufferUsageARB.StreamDraw);
        _gl.DrawArrays(PrimitiveType.Lines, 0, (uint)(count * 2));
        _gl.DepthMask(true);
        _gl.Disable(EnableCap.Blend);
    }

    private unsafe void DrawGlows(RenderWorld world, Camera camera, Matrix4x4 viewProj)
    {
        var flames = world.Lights.Where(l => l.Flame).ToList();
        Animated = flames.Count > 0 || world.Water != null && world.Items.Exists(i => i.Model.IsWater && i.Visible);
        if (flames.Count == 0)
            return;
        if (world.FlameTexture != null)
        {
            DrawFlameParticles(flames, world.FlameTexture, camera, viewProj);
            return;
        }
        // no game texture (no game open): a plain glowing tongue
        ReadOnlySpan<Vector2> corners = [new(-1, -1), new(1, -1), new(1, 1), new(-1, -1), new(1, 1), new(-1, 1)];
        var data = new float[flames.Count * 6 * 9];
        int o = 0;
        foreach (var l in flames)
        {
            var c = Vector3.Normalize(l.Color) * 1.2f;
            foreach (var k in corners)
            {
                data[o++] = l.Position.X; data[o++] = l.Position.Y; data[o++] = l.Position.Z;
                data[o++] = c.X; data[o++] = c.Y; data[o++] = c.Z; data[o++] = 17f;
                data[o++] = k.X; data[o++] = k.Y;
            }
        }
        _gl.Enable(EnableCap.Blend);
        _gl.BlendFunc(BlendingFactor.One, BlendingFactor.One);
        _gl.DepthMask(false);
        _glow.Use();
        _glow.Set("uViewProj", viewProj);
        _glow.Set("uRight", camera.Right);
        _glow.Set("uUp", camera.Up);
        _glow.Set("uTime", (float)_clock.Elapsed.TotalSeconds);
        _gl.BindVertexArray(_glowVao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _glowVbo);
        fixed (float* p = data)
            _gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(data.Length * sizeof(float)), p, BufferUsageARB.StreamDraw);
        _gl.DrawArrays(PrimitiveType.Triangles, 0, (uint)(flames.Count * 6));
        _gl.DepthMask(true);
        _gl.Disable(EnableCap.Blend);
    }

    /// <summary>Puffs per flame of the size of a torch's (bigger fires get more).</summary>
    private const int FlameParticles = 20;

    private static uint Hash(uint x)
    {
        x ^= x >> 16;
        x *= 0x7feb352d;
        x ^= x >> 15;
        x *= 0x846ca68b;
        x ^= x >> 16;
        return x;
    }

    private static float Rnd(uint seed, uint i, uint k) => Hash(seed ^ Hash(i * 0x9E3779B9u + k * 0x85EBCA6Bu)) / 4294967296f;

    private static float Smooth(float a, float b, float x)
    {
        float t = Math.Clamp((x - a) / (b - a), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    /// <summary>
    /// Fire particles. The game builds each fire as a particle system with the texture FirePrt02.rfi (FUN_1000f2a70,
    /// r4 §7.3), but its emitter settings (count, life, speed, colours) are not read from the exe yet, so this is an
    /// approximation fitted to in-game screenshots: puffs rise from the "_Fire" point over about half a second,
    /// shrink, turn and go from a white-yellow core through orange to a dim red tip; their shapes are the texture's
    /// 2 × 2 atlas cells. Each puff's path is a function of time, so nothing is kept between frames.
    /// </summary>
    private unsafe void DrawFlameParticles(List<RenderLight> flames, CpuTexture texture, Camera camera, Matrix4x4 viewProj)
    {
        double now = _clock.Elapsed.TotalSeconds;
        var planes = FrustumPlanes(viewProj);
        Vector3 right = camera.Right, up = camera.Up, eye = camera.Eye;
        int perFlame(RenderLight l) => (int)Math.Clamp(FlameParticles * MathF.Sqrt(l.FlameSize / 0.2f), 8, 64);
        var data = new float[flames.Sum(perFlame) * 6 * 9];
        ReadOnlySpan<Vector2> corners = [new(-1, -1), new(1, -1), new(1, 1), new(-1, -1), new(1, 1), new(-1, 1)];
        Vector3 core = new Vector3(1f, 0.75f, 0.42f) * 2.4f, mid = new Vector3(1f, 0.34f, 0.08f) * 1.1f,
            tip = new Vector3(0.22f, 0.04f, 0.015f) * 0.7f;
        int o = 0, quads = 0;
        foreach (var l in flames)
        {
            var at = l.FlameAt ?? l.Position;
            float s = MathF.Max(l.FlameSize, 0.05f) * 100f; // a torch: 20 units tall
            if (!InFrustum(planes, (at - new Vector3(s * 2f), at + new Vector3(s * 2f, s * 4f, s * 2f))))
                continue;
            uint seed = (uint)l.GetHashCode();
            float bright = Flicker(l, now);
            float sway = MathF.Sin((float)(now * 4.3) + seed % 97) * 0.06f * s;
            int count = perFlame(l);
            for (uint i = 0; i < count; i++)
            {
                float life = 0.45f + 0.25f * Rnd(seed, i, 0xFFFF);
                double u = now / life + Rnd(seed, i, 0xFFFE);
                double whole = Math.Floor(u);
                float f = (float)(u - whole); // age 0..1
                uint k = (uint)(long)whole * 8;
                float angle = Rnd(seed, i, k + 1) * MathF.Tau, radius = MathF.Sqrt(Rnd(seed, i, k + 2)) * 0.2f * s;
                var offset = new Vector3(MathF.Cos(angle), 0, MathF.Sin(angle)) * (radius * (1f - 0.6f * f));
                float height = s * (0.1f + f * (2.5f + 1.0f * Rnd(seed, i, k + 3)));
                var centre = at + offset + new Vector3(sway * f, height, 0);
                // towards the eye, off the floor and the wall: along the line of sight it does not move on screen
                centre += Vector3.Normalize(eye - centre) * (1.2f * s);
                float half = s * (0.46f - 0.26f * f) * (0.8f + 0.4f * Rnd(seed, i, k + 4));
                float turn = Rnd(seed, i, k + 5) * MathF.Tau + (Rnd(seed, i, k + 6) - 0.5f) * 2f * f;
                int cell = (int)(Rnd(seed, i, k + 7) * 4f) & 3;
                var colour = f < 0.45f ? Vector3.Lerp(core, mid, Smooth(0.1f, 0.45f, f)) : Vector3.Lerp(mid, tip, Smooth(0.45f, 0.95f, f));
                float alpha = Smooth(0f, 0.08f, f) * MathF.Pow(1f - f, 0.6f) * bright;
                float cs = MathF.Cos(turn), sn = MathF.Sin(turn);
                var ax = (right * cs + up * sn) * half;
                var ay = (up * cs - right * sn) * half;
                foreach (var c in corners)
                {
                    var p = centre + ax * c.X + ay * c.Y;
                    data[o++] = p.X; data[o++] = p.Y; data[o++] = p.Z;
                    data[o++] = colour.X; data[o++] = colour.Y; data[o++] = colour.Z; data[o++] = alpha;
                    data[o++] = ((cell & 1) + (c.X * 0.5f + 0.5f)) * 0.5f;
                    data[o++] = ((cell >> 1) + (c.Y * 0.5f + 0.5f)) * 0.5f;
                }
                quads++;
            }
        }
        if (quads == 0)
            return;
        _gl.Enable(EnableCap.Blend);
        _gl.BlendFunc(BlendingFactor.One, BlendingFactor.One);
        _gl.DepthMask(false);
        _flame.Use();
        _flame.Set("uViewProj", viewProj);
        _flame.Set("uFire", 0);
        _gl.ActiveTexture(TextureUnit.Texture0);
        _gl.BindTexture(TextureTarget.Texture2D, TextureOf(texture));
        _gl.BindVertexArray(_glowVao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, _glowVbo);
        fixed (float* p = data)
            _gl.BufferData(BufferTargetARB.ArrayBuffer, (nuint)(quads * 6 * 9 * sizeof(float)), p, BufferUsageARB.StreamDraw);
        _gl.DrawArrays(PrimitiveType.Triangles, 0, (uint)(quads * 6));
        _gl.DepthMask(true);
        _gl.Disable(EnableCap.Blend);
    }

    // ---------------------------------------------------------------- uploads

    private void Upload(RenderWorld world, double budgetMs)
    {
        _scene.Learn(world);
        var waiting = _scene.Waiting;
        var sw = Stopwatch.StartNew();
        int done = 0;
        for (; done < waiting.Count && sw.Elapsed.TotalMilliseconds <= budgetMs; done++)
        {
            var g = waiting[done];
            if (!_models.TryGetValue(g.Model, out var gpu))
            {
                _models[g.Model] = gpu = PutOnShelf(g.Model);
                _uploads++;
                foreach (var texture in g.Model.Materials.SelectMany(m => m.Maps))
                    TextureOf(texture);
            }
            if (g.Painted)
                PaintNew(g);
            g.Gpu = gpu;
        }
        waiting.RemoveRange(0, done);
        PendingUploads = waiting.Count;
        UploadSimple(budgetMs: 3);
    }

    /// <summary>
    /// Frees the GPU copies of the models not in <paramref name="keep"/> and of the textures only they used: a view
    /// that shows one model after another (the resource preview, thumbnails) must not keep them all.
    /// </summary>
    public void ForgetModels(IEnumerable<CpuModel> keep)
    {
        var kept = keep as ISet<CpuModel> ?? new HashSet<CpuModel>(keep);
        var gl = _gl;
        foreach (var model in _models.Keys.Where(m => !kept.Contains(m)).ToList())
        {
            Free(_models[model]);
            _models.Remove(model);
        }
        _scene.Reset();
        ForgetNumbers();
        var used = new HashSet<CpuTexture>();
        foreach (var texture in kept.SelectMany(m => m.Materials).SelectMany(m => m.Maps))
            used.Add(texture);
        foreach (var texture in _textures.Keys.Where(t => !used.Contains(t)).ToList())
        {
            gl.DeleteTexture(_textures[texture]);
            _textures.Remove(texture);
        }
        ForgetLarge();
    }

    /// <summary>Drops the uploaded copy of a texture: its next use uploads it again (its pixels changed).</summary>
    public void ForgetTexture(CpuTexture texture)
    {
        if (_textures.Remove(texture, out var id))
            _gl.DeleteTexture(id);
    }

    public int UploadedModels => _models.Count;
    public int UploadedTextures => _textures.Count;

    private unsafe uint TextureOf(CpuTexture t)
    {
        if (_textures.TryGetValue(t, out var id))
            return id;
        // a garment's picture is painted before the frame (Upload); until then the material does without it
        if (t.Paint != null)
            return 0;
        var gl = _gl;
        id = gl.GenTexture();
        gl.BindTexture(TextureTarget.Texture2D, id);
        gl.PixelStore(PixelStoreParameter.UnpackAlignment, 1);
        for (int i = 0; i < t.Levels.Count; i++)
        {
            var (w, h, data) = t.Levels[i];
            fixed (byte* p = data)
            {
                if (t.CompressedFormat != 0)
                    gl.CompressedTexImage2D(TextureTarget.Texture2D, i, (InternalFormat)t.CompressedFormat, (uint)w, (uint)h, 0, (uint)data.Length, p);
                else
                    gl.TexImage2D(TextureTarget.Texture2D, i, InternalFormat.Rgba8, (uint)w, (uint)h, 0, PixelFormat.Rgba, PixelType.UnsignedByte, p);
            }
        }
        int levels = t.Levels.Count;
        if (t.GenerateMipmaps)
        {
            gl.GenerateMipmap(TextureTarget.Texture2D);
            levels = 2;
        }
        else
        {
            gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMaxLevel, levels - 1);
        }
        gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter,
            (int)(levels > 1 ? TextureMinFilter.LinearMipmapLinear : TextureMinFilter.Linear));
        gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
        gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.Repeat);
        gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.Repeat);
        if (_device.Anisotropy)
            gl.TexParameter(TextureTarget.Texture2D, (TextureParameterName)0x84FE, Math.Min(8f, _device.MaxAnisotropy));
        if (t.Grey)
        {
            // one-channel RGTC1: read red into green and blue too, so it samples as grey (alpha is 1 already)
            gl.TexParameter(TextureTarget.Texture2D, (TextureParameterName)0x8E43, (int)GLEnum.Red);
            gl.TexParameter(TextureTarget.Texture2D, (TextureParameterName)0x8E44, (int)GLEnum.Red);
        }
        var err = gl.GetError();
        if (err != GLEnum.NoError)
            Log.Warn("render", $"Текстура {t.Key}: ошибка OpenGL {err} (формат 0x{t.CompressedFormat:X}, {t.Width}×{t.Height})");
        _textures[t] = id;
        return id;
    }

    private unsafe uint Solid(byte r, byte g, byte b, byte a)
    {
        uint id = _gl.GenTexture();
        _gl.BindTexture(TextureTarget.Texture2D, id);
        byte* px = stackalloc byte[4] { r, g, b, a };
        _gl.TexImage2D(TextureTarget.Texture2D, 0, InternalFormat.Rgba8, 1, 1, 0, PixelFormat.Rgba, PixelType.UnsignedByte, px);
        _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Nearest);
        _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Nearest);
        return id;
    }

    private unsafe uint MakeCube(int size)
    {
        uint id = _gl.GenTexture();
        _gl.BindTexture(TextureTarget.TextureCubeMap, id);
        for (int f = 0; f < 6; f++)
            _gl.TexImage2D(TextureTarget.TextureCubeMapPositiveX + f, 0, InternalFormat.DepthComponent24, (uint)size, (uint)size, 0,
                PixelFormat.DepthComponent, PixelType.UnsignedInt, null);
        _gl.TexParameter(TextureTarget.TextureCubeMap, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
        _gl.TexParameter(TextureTarget.TextureCubeMap, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
        _gl.TexParameter(TextureTarget.TextureCubeMap, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
        _gl.TexParameter(TextureTarget.TextureCubeMap, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
        _gl.TexParameter(TextureTarget.TextureCubeMap, TextureParameterName.TextureWrapR, (int)TextureWrapMode.ClampToEdge);
        _gl.TexParameter(TextureTarget.TextureCubeMap, TextureParameterName.TextureCompareMode, (int)GLEnum.CompareRefToTexture);
        _gl.TexParameter(TextureTarget.TextureCubeMap, TextureParameterName.TextureCompareFunc, (int)GLEnum.Lequal);
        if (size == 1)
        {
            // an empty depth cube compares as "lit": clear it to the far plane
            _gl.BindFramebuffer(FramebufferTarget.Framebuffer, _shadowFbo);
            var none = DrawBufferMode.None;
            _gl.DrawBuffers(1, &none);
            _gl.ReadBuffer(ReadBufferMode.None);
            _gl.Viewport(0, 0, 1, 1);
            _gl.DepthMask(true);
            // the default clear depth (1.0) is the far plane; glClearDepth itself is not in OpenGL ES
            for (int f = 0; f < 6; f++)
            {
                _gl.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthAttachment,
                    TextureTarget.TextureCubeMapPositiveX + f, id, 0);
                _gl.Clear(ClearBufferMask.DepthBufferBit);
            }
            _gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
        }
        return id;
    }

    private unsafe (uint Vao, uint Vbo) MakeStream(int floats, (uint Location, int Size, int Offset)[] attributes)
    {
        uint vao = _gl.GenVertexArray();
        uint vbo = _gl.GenBuffer();
        _gl.BindVertexArray(vao);
        _gl.BindBuffer(BufferTargetARB.ArrayBuffer, vbo);
        foreach (var (loc, size, offset) in attributes)
        {
            _gl.EnableVertexAttribArray(loc);
            _gl.VertexAttribPointer(loc, size, VertexAttribPointerType.Float, false, (uint)(floats * sizeof(float)), (void*)(offset * sizeof(float)));
        }
        _gl.BindVertexArray(0);
        return (vao, vbo);
    }

    private void EnsureTargets(int width, int height, int samples)
    {
        if (width == _width && height == _height && samples == _samples && _resolveFbo != 0)
            return;
        DeleteTargets();
        var gl = _gl;
        _width = width;
        _height = height;
        _samples = samples;
        // the game's scene target: 8-bit sRGB (GL_SRGB8), linear values clip at 1 (r4 §3.4)
        (_resolveFbo, _resolveTex) = ColorTarget(width, height, InternalFormat.Srgb8Alpha8, linear: true);
        (_halfFbo, _halfTex) = ColorTarget(Math.Max(1, width / 2), Math.Max(1, height / 2), InternalFormat.Srgb8Alpha8, linear: true);
        (_quarterFboA, _quarterTexA) = ColorTarget(Math.Max(1, width / 4), Math.Max(1, height / 4), InternalFormat.Srgb8Alpha8, linear: true);
        (_quarterFboB, _quarterTexB) = ColorTarget(Math.Max(1, width / 4), Math.Max(1, height / 4), InternalFormat.Srgb8Alpha8, linear: true);
        (_outFbo, _outTex) = ColorTarget(width, height, InternalFormat.Rgba8, linear: false);
        (_maskFbo, _maskTex) = ColorTarget(width, height, InternalFormat.Rgba8, linear: true);
        gl.BindFramebuffer(FramebufferTarget.Framebuffer, _resolveFbo);
        if (samples > 1)
        {
            _msaaColor = gl.GenRenderbuffer();
            gl.BindRenderbuffer(RenderbufferTarget.Renderbuffer, _msaaColor);
            gl.RenderbufferStorageMultisample(RenderbufferTarget.Renderbuffer, (uint)samples, InternalFormat.Srgb8Alpha8, (uint)width, (uint)height);
            _msaaDepth = gl.GenRenderbuffer();
            gl.BindRenderbuffer(RenderbufferTarget.Renderbuffer, _msaaDepth);
            gl.RenderbufferStorageMultisample(RenderbufferTarget.Renderbuffer, (uint)samples, InternalFormat.DepthComponent24, (uint)width, (uint)height);
            _msaaFbo = gl.GenFramebuffer();
            gl.BindFramebuffer(FramebufferTarget.Framebuffer, _msaaFbo);
            gl.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, RenderbufferTarget.Renderbuffer, _msaaColor);
            gl.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthAttachment, RenderbufferTarget.Renderbuffer, _msaaDepth);
        }
        else
        {
            // no multisampling: draw straight into the resolve target with its own depth buffer
            _msaaDepth = gl.GenRenderbuffer();
            gl.BindRenderbuffer(RenderbufferTarget.Renderbuffer, _msaaDepth);
            gl.RenderbufferStorage(RenderbufferTarget.Renderbuffer, InternalFormat.DepthComponent24, (uint)width, (uint)height);
            gl.FramebufferRenderbuffer(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthAttachment, RenderbufferTarget.Renderbuffer, _msaaDepth);
            _msaaFbo = _resolveFbo;
        }
        var status = gl.CheckFramebufferStatus(FramebufferTarget.Framebuffer);
        if (status != GLEnum.FramebufferComplete)
            Log.Error("render", $"Кадр {width}×{height} (MSAA {samples}) не собран: {status}");
        gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
    }

    /// <summary>A texture with its framebuffer; linear filtering for the bloom passes that sample it scaled.</summary>
    private unsafe (uint Fbo, uint Tex) ColorTarget(int width, int height, InternalFormat format, bool linear)
    {
        var gl = _gl;
        uint tex = gl.GenTexture();
        gl.BindTexture(TextureTarget.Texture2D, tex);
        gl.TexImage2D(TextureTarget.Texture2D, 0, format, (uint)width, (uint)height, 0, PixelFormat.Rgba, PixelType.UnsignedByte, null);
        var filter = (int)(linear ? TextureMinFilter.Linear : TextureMinFilter.Nearest);
        gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, filter);
        gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, filter);
        gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
        gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
        uint fbo = gl.GenFramebuffer();
        gl.BindFramebuffer(FramebufferTarget.Framebuffer, fbo);
        gl.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, TextureTarget.Texture2D, tex, 0);
        var status = gl.CheckFramebufferStatus(FramebufferTarget.Framebuffer);
        if (status != GLEnum.FramebufferComplete)
            Log.Error("render", $"Цель кадра {width}×{height} ({format}) не собрана: {status}");
        return (fbo, tex);
    }

    private void DeleteTargets()
    {
        var gl = _gl;
        ForgetBehind();
        foreach (var f in new[] { _halfFbo, _quarterFboA, _quarterFboB, _outFbo, _maskFbo })
            if (f != 0) gl.DeleteFramebuffer(f);
        foreach (var t in new[] { _halfTex, _quarterTexA, _quarterTexB, _outTex, _maskTex })
            if (t != 0) gl.DeleteTexture(t);
        _halfFbo = _quarterFboA = _quarterFboB = _outFbo = _maskFbo = _halfTex = _quarterTexA = _quarterTexB = _outTex = _maskTex = 0;
        if (_msaaFbo != 0 && _msaaFbo != _resolveFbo) gl.DeleteFramebuffer(_msaaFbo);
        if (_resolveFbo != 0) gl.DeleteFramebuffer(_resolveFbo);
        if (_msaaColor != 0) gl.DeleteRenderbuffer(_msaaColor);
        if (_msaaDepth != 0) gl.DeleteRenderbuffer(_msaaDepth);
        if (_resolveTex != 0) gl.DeleteTexture(_resolveTex);
        _msaaFbo = _resolveFbo = _msaaColor = _msaaDepth = _resolveTex = 0;
    }

    // ---------------------------------------------------------------- culling

    private static Vector4[] FrustumPlanes(Matrix4x4 m)
    {
        var c1 = new Vector4(m.M11, m.M21, m.M31, m.M41);
        var c2 = new Vector4(m.M12, m.M22, m.M32, m.M42);
        var c3 = new Vector4(m.M13, m.M23, m.M33, m.M43);
        var c4 = new Vector4(m.M14, m.M24, m.M34, m.M44);
        return [c4 + c1, c4 - c1, c4 + c2, c4 - c2, c4 + c3, c4 - c3];
    }

    private static bool InFrustum(Vector4[] planes, (Vector3 Min, Vector3 Max) b)
    {
        foreach (var p in planes)
        {
            var v = new Vector3(p.X >= 0 ? b.Max.X : b.Min.X, p.Y >= 0 ? b.Max.Y : b.Min.Y, p.Z >= 0 ? b.Max.Z : b.Min.Z);
            if (p.X * v.X + p.Y * v.Y + p.Z * v.Z + p.W < 0)
                return false;
        }
        return true;
    }

    private static bool SphereBox(Vector3 c, float r, (Vector3 Min, Vector3 Max) b)
    {
        var q = Vector3.Clamp(c, b.Min, b.Max);
        return Vector3.DistanceSquared(q, c) <= r * r;
    }

    public void Dispose()
    {
        var gl = _gl;
        DeleteTargets();
        foreach (var shelf in _shelves.Concat(_models.Values.Select(m => m.Shelf)).Distinct().ToList())
            Drop(shelf);
        _models.Clear();
        _scene.Reset();
        if (_commandBuffer != 0)
            gl.DeleteBuffer(_commandBuffer);
        ForgetGround();
        ForgetWater();
        _water.Dispose();
        _waves.Dispose();
        foreach (uint t in _wavePictures)
            _gl.DeleteTexture(t);
        foreach (uint f in _waveFrames)
            _gl.DeleteFramebuffer(f);
        foreach (var t in _textures.Values)
            gl.DeleteTexture(t);
        _textures.Clear();
        foreach (var s in _shadows)
            gl.DeleteTexture(s.Cube);
        ForgetSky();
        gl.DeleteTexture(_white);
        gl.DeleteTexture(_flatNormal);
        gl.DeleteTexture(_dummyCube);
        gl.DeleteBuffer(_instanceVbo);
        gl.DeleteBuffer(_lineVbo);
        gl.DeleteBuffer(_glowVbo);
        gl.DeleteVertexArray(_lineVao);
        gl.DeleteVertexArray(_glowVao);
        gl.DeleteVertexArray(_emptyVao);
        gl.DeleteFramebuffer(_shadowFbo);
        _lit.Dispose();
        _depth.Dispose();
        _line.Dispose();
        _glow.Dispose();
        _flame.Dispose();
        _copy.Dispose();
        _bright.Dispose();
        _blur.Dispose();
        _post.Dispose();
        _mask.Dispose();
        _outline.Dispose();
        DisposeCloth();
    }
}
