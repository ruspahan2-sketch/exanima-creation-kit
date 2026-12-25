using System.Numerics;
using Eck.Core.Levels;
using Eck.Core.Models;
using Silk.NET.OpenGL;

namespace Eck.Editor.Render;

/// <summary>
/// The sky over a level (0.9.69): the sun or the moon with a shadow, the light from above, fog, wet stones, rain; the sky itself and the haze of the free camera: Renderer.Air.cs. The colours and the direction are the
/// game's own (<see cref="LevelSkyLight"/>); its voxel volume, which carries that light round corners, is not ported: a map seen from above says how much of the sky a point sees.
/// </summary>
public sealed partial class Renderer
{
    /// <summary>The first texture unit after those of the materials and the lights.</summary>
    private const int SunUnit = 5 + Shaders.MaxShadows;
    private const int SunSize = 4096, AboveSize = 1024;

    // The light the game's voxels carry is not ported; these numbers stand for it. They are fitted to 27 pictures of the game under the same skies — its arena, the start room with a floor and
    // with a painted ground, exanima01, 02 and 03: nine steps of 255 off on average (research/evidence/sky_report.md; found anew in 0.9.70, when the ground got its own colours).

    /// <summary>How strong the light from above is in the shade.</summary>
    public static float SkyShare { get; set; } = 0.19f;
    /// <summary>The share of the light everywhere (<see cref="SkyLight.Base"/>).</summary>
    public static float SkyBase { get; set; } = 0.38f;
    /// <summary>How much of the sun comes back from the ground.</summary>
    public static float SunBack { get; set; } = 0.0245f;
    /// <summary>How much stronger the sun is here than its number says.</summary>
    public static float SunGain { get; set; } = 1.4f;
    /// <summary>How the air of the fog shines (the game sums up the light along the way; in the open it comes to the same whatever the hour: the colour of the fog has the hour in it).</summary>
    public static float FogGain { get; set; } = 0.58f;
    /// <summary>How much of the light the air holds in a narrow place, and how much more in a wide one.</summary>
    public static float WideLeast { get; set; } = 0.35f;
    public static float WideMore { get; set; } = 0.8f;
    /// <summary>How bright the sky is in what mirrors it: fitted to a pond of the kit's in the game at noon.</summary>
    public static float SkyMirror { get; set; } = 9f;
    /// <summary>How much more of the light of the sky falls on what faces it than on a wall.</summary>
    public static float SkyUp { get; set; } = 1.1f;
    /// <summary>How much stronger the indirect light of the lamps is under a sky.</summary>
    public static float OutdoorGi { get; set; } = 2.5f;

    /// <summary>A shadow map of a light from one side: a square of the level.</summary>
    private sealed class FlatMap
    {
        public uint Texture;
        public int Size;
        public Matrix4x4 Matrix = Matrix4x4.Identity;
        public Vector3 Centre, Direction;
        public float Reach;
        public int Version = -1, Uploads;
        public bool Incomplete;
        /// <summary>When it was drawn, and how long that took, ms: in a large level it is not drawn anew at every step of an edit.</summary>
        public long Drawn;
        public double Cost;
    }

    private readonly ShaderProgram _sky;
    private readonly FlatMap _sun = new(), _above = new();
    /// <summary>A map waits to be drawn anew: the view goes on by itself until it is.</summary>
    private bool _stale;

    /// <summary>What the camera looks at on the ground, and how far off that is.</summary>
    public static (Vector3 At, float Distance) Focus(Camera camera)
    {
        if (camera.Orthographic)
            return (camera.Pivot, Math.Max(500, Vector3.Distance(camera.Eye, camera.Pivot)));
        float d = camera.Forward.Y < -0.08f ? camera.Eye.Y / -camera.Forward.Y : 2000;
        d = Math.Clamp(d, 300, 12000);
        return (camera.Eye + camera.Forward * d, d);
    }

    private int UpdateSun(RenderWorld world, Camera camera)
    {
        if (world.Sky is not { } sky)
        {
            // (a sampler of shadows must have a map to read even when nothing asks it)
            foreach (var m in new[] { _sun, _above })
                if (m.Texture == 0)
                    MakeFlat(m, 1);
            if (_wide == 0)
                MakeWide([0], 1, 1);
            return 0;
        }
        UpdateWide(world);
        var (at, distance) = Focus(camera);
        float near = Math.Clamp(distance * 1.1f + 900, 2200, 14000);
        int redraws = 0;
        _stale = false;
        foreach (var (map, size, direction) in new[] { (_sun, SunSize, sky.Direction), (_above, AboveSize, Vector3.UnitY) })
        {
            // the whole level on one map, whatever the camera does; a very large one — what the camera looks at, with room to spare
            var (centre, reach) = Whole(direction);
            bool whole = reach <= 7000;
            bool there = whole ? map.Centre == centre && map.Reach == reach : Vector3.Distance(map.Centre, at) < near * 0.5f && map.Reach > near * 1.4f && map.Reach < near * 3;
            bool same = map.Version == world.Version && !(map.Incomplete && map.Uploads != _uploads);
            if (map.Size == size && map.Direction == direction && there && same)
                continue;
            // (an edit, or models that are still coming, in a large level: not at every frame; the sky above moves nothing one sees)
            if (map.Size == size && map.Direction == direction && map.Version >= 0 && Environment.TickCount64 - map.Drawn < map.Cost * 4 + (map == _above ? 300 : 0) && (there || whole))
            {
                _stale = true;
                continue;
            }
            if (map.Size != size)
                MakeFlat(map, size);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            (map.Centre, map.Reach) = whole ? (centre, reach) : (at, near * 2);
            (map.Direction, map.Version, map.Uploads) = (direction, world.Version, _uploads);
            map.Incomplete = RenderFlat(world, map);
            (map.Drawn, map.Cost) = (Environment.TickCount64, clock.Elapsed.TotalMilliseconds);
            redraws++;
        }
        return redraws;
    }

    /// <summary>What is to be on a map to have the whole level, seen from that side.</summary>
    private (Vector3 Centre, float Reach) Whole(Vector3 direction)
    {
        var (lo, hi) = _level;
        var centre = (lo + hi) / 2;
        var up = MathF.Abs(direction.Y) > 0.95f ? Vector3.UnitZ : Vector3.UnitY;
        var side = Vector3.Normalize(Vector3.Cross(up, direction));
        up = Vector3.Cross(direction, side);
        var half = (hi - lo) / 2;
        float Along(Vector3 axis) => MathF.Abs(axis.X) * half.X + MathF.Abs(axis.Y) * half.Y + MathF.Abs(axis.Z) * half.Z;
        return (centre, MathF.Max(Along(side), Along(up)) * 1.02f + 50);
    }

    /// <summary>The box round all that casts a shadow.</summary>
    private (Vector3 Lo, Vector3 Hi) _level;
    private uint _wide;
    private int _wideVersion = -1;
    private bool _wideStale;
    private long _wideAt;
    private Vector4 _widePlace = new(0, 0, 1, 1);

    /// <summary>
    /// How much ground lies open round every place of the level, 0…1. In the game the light of the sky and of the sunlit ground goes from voxel to voxel for some fifteen metres before it is lost:
    /// in a wide yard there is much of it, in a passage little. Here the plan of the level, blurred so far, says the same roughly.
    /// </summary>
    private void UpdateWide(RenderWorld world)
    {
        _wideStale = _wideVersion != world.Version && _wideVersion >= 0 && Environment.TickCount64 - _wideAt < 400;
        if (_wideStale || _wideVersion == world.Version)
            return;
        (_wideVersion, _wideAt) = (world.Version, Environment.TickCount64);
        var boxes = world.Items.Where(i => i.Visible && i.CastShadows && world.LayerVisible(i.Layer)).Select(i => i.WorldBounds).Where(b => b.Max.X - b.Min.X < 20000 && b.Max.Z - b.Min.Z < 20000).ToList();
        if (boxes.Count == 0)
        {
            _level = default;
            MakeWide([0], 1, 1);
            return;
        }
        _level = (boxes.Aggregate(new Vector3(float.MaxValue), (v, b) => Vector3.Min(v, b.Min)), boxes.Aggregate(new Vector3(float.MinValue), (v, b) => Vector3.Max(v, b.Max)));
        const float margin = 2000, blur = 1000;
        var lo = new Vector2(_level.Lo.X - margin, _level.Lo.Z - margin);
        var hi = new Vector2(_level.Hi.X + margin, _level.Hi.Z + margin);
        float cell = Math.Max(100, Math.Max(hi.X - lo.X, hi.Y - lo.Y) / 160);
        int w = Math.Clamp((int)MathF.Ceiling((hi.X - lo.X) / cell), 1, 160), h = Math.Clamp((int)MathF.Ceiling((hi.Y - lo.Y) / cell), 1, 160);
        var plan = new float[w * h];
        foreach (var (min, max) in boxes)
            for (int z = Math.Max(0, (int)MathF.Round((min.Z - lo.Y) / cell)); z < Math.Min(h, (int)MathF.Round((max.Z - lo.Y) / cell)); z++)
                for (int x = Math.Max(0, (int)MathF.Round((min.X - lo.X) / cell)); x < Math.Min(w, (int)MathF.Round((max.X - lo.X) / cell)); x++)
                    plan[z * w + x] = 1;
        int reach = Math.Max(1, (int)(2.5f * blur / cell));
        var kernel = Enumerable.Range(-reach, 2 * reach + 1).Select(k => MathF.Exp(-0.5f * k * k * cell * cell / (blur * blur))).ToArray();
        float all = kernel.Sum();
        var across = new float[w * h];
        var bytes = new byte[w * h];
        for (int z = 0; z < h; z++)
            for (int x = 0; x < w; x++)
            {
                float sum = 0;
                for (int k = Math.Max(-reach, -x); k <= Math.Min(reach, w - 1 - x); k++)
                    sum += plan[z * w + x + k] * kernel[k + reach];
                across[z * w + x] = sum / all;
            }
        for (int z = 0; z < h; z++)
            for (int x = 0; x < w; x++)
            {
                float sum = 0;
                for (int k = Math.Max(-reach, -z); k <= Math.Min(reach, h - 1 - z); k++)
                    sum += across[(z + k) * w + x] * kernel[k + reach];
                bytes[z * w + x] = (byte)(Math.Clamp(WideLeast + WideMore * sum / all, 0, 1) * 255);
            }
        MakeWide(bytes, w, h);
        _widePlace = new Vector4(lo.X, lo.Y, 1 / (w * cell), 1 / (h * cell));
    }

    private unsafe void MakeWide(byte[] plan, int w, int h)
    {
        if (_wide == 0)
            _wide = _gl.GenTexture();
        _gl.ActiveTexture(TextureUnit.Texture0);
        _gl.BindTexture(TextureTarget.Texture2D, _wide);
        _gl.PixelStore(PixelStoreParameter.UnpackAlignment, 1);
        fixed (byte* p = plan)
            _gl.TexImage2D(TextureTarget.Texture2D, 0, InternalFormat.R8, (uint)w, (uint)h, 0, PixelFormat.Red, PixelType.UnsignedByte, p);
        _gl.PixelStore(PixelStoreParameter.UnpackAlignment, 4);
        _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
        _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
        _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
        _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
        _gl.BindTexture(TextureTarget.Texture2D, 0);
    }

    /// <summary>A projection of a box to OpenGL's cube.</summary>
    private static Matrix4x4 Ortho(float half, float near, float far) =>
        new(1 / half, 0, 0, 0, 0, 1 / half, 0, 0, 0, 0, -2 / (far - near), 0, 0, 0, -(far + near) / (far - near), 1);

    private unsafe void MakeFlat(FlatMap map, int size)
    {
        if (map.Texture == 0)
            map.Texture = _gl.GenTexture();
        map.Size = size;
        map.Version = -1;
        _gl.ActiveTexture(TextureUnit.Texture0);
        _gl.BindTexture(TextureTarget.Texture2D, map.Texture);
        _gl.TexImage2D(TextureTarget.Texture2D, 0, InternalFormat.DepthComponent24, (uint)size, (uint)size, 0, PixelFormat.DepthComponent, PixelType.UnsignedInt, null);
        _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Linear);
        _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
        _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge);
        _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge);
        _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureCompareMode, (int)GLEnum.CompareRefToTexture);
        _gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureCompareFunc, (int)GLEnum.Lequal);
        _gl.BindTexture(TextureTarget.Texture2D, 0);
    }

    /// <summary>Draws the level as the light sees it; true when some models are not uploaded yet.</summary>
    private unsafe bool RenderFlat(RenderWorld world, FlatMap map)
    {
        var gl = _gl;
        float far = MathF.Max(map.Reach * 1.5f, Vector3.Distance(_level.Lo, _level.Hi) / 2) + 500;
        var up = MathF.Abs(map.Direction.Y) > 0.95f ? Vector3.UnitZ : Vector3.UnitY;
        var view = Matrix4x4.CreateLookAt(map.Centre + map.Direction * far, map.Centre, up);
        // the map moves by whole texels: shadows do not swim while the camera goes
        float texel = 2 * map.Reach / map.Size;
        view.M41 = MathF.Round(view.M41 / texel) * texel;
        view.M42 = MathF.Round(view.M42 / texel) * texel;
        map.Matrix = view * Ortho(map.Reach, 1, far * 2);
        bool Falls(RenderItem item)
        {
            var (min, max) = item.WorldBounds;
            var c = Vector3.Transform((min + max) * 0.5f, view);
            float r = Vector3.Distance(min, max) * 0.5f;
            return MathF.Abs(c.X) < map.Reach + r && MathF.Abs(c.Y) < map.Reach + r;
        }
        // (what is less than two dots of the map throws no shadow one could see)
        float least = map.Reach / map.Size * 2;
        // (grass casts a shadow of the sun, but takes no sky from the ground it grows on)
        bool incomplete = GatherShadows(_scene.Of(world, item => item.CastShadows && item.Ball.W > least && Falls(item) ? Coarse.LevelFor(item.Ball.W / (2 * map.Reach) * map.Size) : -1), grass: map == _sun);
        gl.BindFramebuffer(FramebufferTarget.Framebuffer, _shadowFbo);
        var none = DrawBufferMode.None;
        gl.DrawBuffers(1, &none);
        gl.ReadBuffer(ReadBufferMode.None);
        gl.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthAttachment, TextureTarget.Texture2D, map.Texture, 0);
        gl.Viewport(0, 0, (uint)map.Size, (uint)map.Size);
        gl.Enable(EnableCap.DepthTest);
        gl.DepthMask(true);
        gl.Disable(EnableCap.CullFace);
        _culling = false;
        gl.Disable(EnableCap.Blend);
        gl.Enable(EnableCap.PolygonOffsetFill);
        gl.PolygonOffset(2f, 4f);
        gl.Clear(ClearBufferMask.DepthBufferBit);
        _depth.Use();
        _depth.Set("uViewProj", map.Matrix);
        DrawShadows(oneSided: true);
        gl.Disable(EnableCap.PolygonOffsetFill);
        gl.BindVertexArray(0);
        gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
        return incomplete;
    }

    /// <summary>The sky's numbers for the shader of the surfaces, which is in use.</summary>
    private void SetSun(ShaderProgram to, RenderWorld world, Camera camera)
    {
        var gl = _gl;
        gl.ActiveTexture(TextureUnit.Texture0 + SunUnit);
        gl.BindTexture(TextureTarget.Texture2D, _sun.Texture);
        gl.ActiveTexture(TextureUnit.Texture0 + SunUnit + 1);
        gl.BindTexture(TextureTarget.Texture2D, _above.Texture);
        gl.ActiveTexture(TextureUnit.Texture0 + SunUnit + 2);
        gl.BindTexture(TextureTarget.Texture2D, _wide);
        if (world.Sky is not { } sky)
        {
            to.Set("uSunOn", 0);
            to.Set("uFogAway", Vector4.Zero);
            to.Set("uWet", 0f);
            return;
        }
        to.Set("uSunOn", 1);
        to.Set("uSunDir", sky.Direction);
        to.Set("uWideAt", _widePlace);
        to.Set("uSunColor", new Vector4(sky.Sun * (TwoOverPi * SunGain), (6 + 26 * sky.Soft) / (2 * _sun.Reach)));
        to.Set("uSunMat", _sun.Matrix);
        to.Set("uAboveMat", _above.Matrix);
        to.Set("uSkyLight", sky.Above * SkyShare + sky.Base * SkyBase);
        to.Set("uSunBack", SunBack);
        to.Set("uSkyUp", SkyUp);
        to.Set("uSkyMirror", SkyMirror);
        float far = FarOf(world, sky);
        // (a parallel view has no eye the fog could be counted from)
        to.Set("uFogAway", new Vector4(sky.FogAway, camera.Orthographic ? 0 : 1 / far));
        to.Set("uFogTowards", sky.FogTowards);
        to.Set("uFogLight", FogGain);
        to.Set("uWet", sky.Wet);
    }

    /// <summary>Where the fog ends, cm from the eye.</summary>
    private static float FarOf(RenderWorld world, SkyLight sky) => 100 * Math.Max(sky.FogMetres, world.FogAtLeast) + 100;

    private readonly List<(Vector3 A, Vector3 B, Vector4 Color)> _drops = [];

    /// <summary>Drops round what the camera looks at: each falls through a box over and over.</summary>
    private void DrawRain(RenderWorld world, Camera camera, Matrix4x4 viewProj)
    {
        if (world.Sky is not { } sky)
            return;
        if (_stale || _wideStale)
            Animated = true;
        if (world.Weather is not { Rain: > 0 } weather)
            return;
        Animated = true;
        var (at, distance) = Focus(camera);
        float side = Math.Clamp(distance * 0.8f, 500, 3200), top = Math.Clamp(distance * 0.8f, 700, 2600), speed = 1500 + 500 * weather.Rain, slant = weather.Wind * 0.2f;
        double t = _clock.Elapsed.TotalSeconds;
        int count = (int)(3600 * weather.Rain);
        // the colour of the fog, a little brighter than in the game, where one hardly sees them but on the dark
        var light = sky.FogAway * 0.7f + new Vector3(0.004f);
        var colour = new Vector4(Srgb.FromLinear(light.X), Srgb.FromLinear(light.Y), Srgb.FromLinear(light.Z), 1);
        _drops.Clear();
        for (uint i = 0; i < count; i++)
        {
            float h = Rnd(77, i, 2) * top, len = 22 + 30 * Rnd(77, i, 3);
            float y = top - (float)((h + t * speed * (0.85f + 0.3f * Rnd(77, i, 4))) % top);
            // (a place of its own for every fall)
            uint fall = (uint)((h + t * speed * (0.85f + 0.3f * Rnd(77, i, 4))) / top);
            var p = at + new Vector3((Rnd(fall, i, 0) * 2 - 1) * side + (top - y) * slant, y - at.Y, (Rnd(fall, i, 1) * 2 - 1) * side);
            _drops.Add((p, p + new Vector3(-len * slant, len, 0), colour));
        }
        DrawLineSet(_drops, _drops.Count, viewProj, add: true);
    }

    private void ForgetSky()
    {
        _gl.DeleteTexture(_sun.Texture);
        _gl.DeleteTexture(_above.Texture);
        _gl.DeleteTexture(_wide);
    }
}
