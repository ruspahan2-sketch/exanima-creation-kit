using System.Numerics;
using Eck.Core.Diagnostics;
using Eck.Core.Levels;
using Silk.NET.OpenGL;

namespace Eck.Editor.Render;

/// <summary>
/// The open air of the free camera (0.9.78): one haze over all that is seen, the sky and the sea behind it, and the look into the water — by the words and the numbers of the module, which shows the same in the game in the
/// views from behind and out of the eyes (<see cref="OpenAir"/>). The game's own camera keeps the fog the game has (<see cref="SetSun"/>).
/// </summary>
public sealed partial class Renderer
{
    private const string AirNumbers = "uniform vec4 " + OpenAir.Names + ";\n";
    // (not fields: in what order those of the files of one class are filled nobody says)
    private static string LitFragment => Shaders.LitFragment.Replace("//<air>", AirNumbers + OpenAir.HazeText + OpenAir.HairText);
    private static string SkyFragment => Shaders.SkyFragment.Replace("//<air>", AirNumbers + OpenAir.HazeText + OpenAir.SkyText);
    /// <summary>Texture units of the water: the picture of what is solid, and its depth (4…11 are the shadows of the lamps, 13…15 the sky's).</summary>
    private const int BackUnit = 1, DeepUnit = 4 + Shaders.MaxShadows;

    /// <summary>The air of the picture that is drawn now.</summary>
    private OpenAir _air;
    /// <summary>The water over the hair of a pass, by its pieces.</summary>
    private readonly Dictionary<int, Vector4> _over = [];
    private uint _behindFbo, _behindTex, _behindDepth;
    private bool _behindBad;

    /// <summary>The air for this camera: the haze lies over everything where one looks along the ground, not from above as the game does.</summary>
    private void SetAir(RenderWorld world, Camera camera)
    {
        bool open = world.OpenView && !camera.Orthographic;
        _air = world.Sky is { } sky && world.Weather is { } weather
            ? OpenAir.Of(sky, weather, camera.Eye, open, SeaOf(world), FarOf(world, sky), _clock.Elapsed.TotalSeconds, world.LayerVisible(Scene.LevelView.Terrain) ? world.Land : default).InWater(world.Water?.SheetAt(camera.Eye.X, camera.Eye.Z))
            : new OpenAir { Eye = new Vector4(camera.Eye, 0), Sun = new Vector4(0, 1, 0, OpenAir.NoSea) };
    }

    private WaterMap? _seaOf;
    private float _sea = OpenAir.NoSea;

    /// <summary>How high the sheet of the level's sea lies, as WaterSea of eck_water.c.</summary>
    private float SeaOf(RenderWorld world)
    {
        if (!ReferenceEquals(_seaOf, world.Water))
        {
            _seaOf = world.Water;
            _sea = OpenAir.NoSea;
            foreach (var pool in world.Water?.Pools.Values ?? [])
                if (pool.Sea)
                {
                    _sea = GroundWater.SheetOf(pool);
                    break;
                }
        }
        return _sea;
    }

    /// <summary>Its numbers for a shader, which is in use.</summary>
    private void SetAir(ShaderProgram to)
    {
        to.Set("eckEye", _air.Eye);
        to.Set("eckSun", _air.Sun);
        to.Set("eckAway", _air.Away);
        to.Set("eckTowards", _air.Towards);
        to.Set("eckShine", _air.Shine);
        to.Set("eckEnds", _air.Ends);
        to.Set("eckLight", _air.Light);
        to.Set("eckAbove", _air.Above);
        to.Set("eckMore", _air.More);
    }

    /// <summary>What the hair of a group has to know of the water over it, once its sheets are painted (<c>DeepHair</c> of eck_deep.c).</summary>
    private static Vector4 WaterOver(Gathering.Group heads, RenderWorld world)
    {
        foreach (var level in heads.Things)
            foreach (var head in level)
                if (world.Water?.SheetAt(head.Ball.X, head.Ball.Z) is { } water && head.Ball.Y < water.Sheet + 60)
                    return new Vector4(water.Sheet, 1, water.Sea ? 1 : 0, 0);
        return default;
    }

    private void DrawSky(RenderWorld world, Camera camera, Matrix4x4 viewProj)
    {
        if (_air.Eye.W < 0.5f || !Matrix4x4.Invert(viewProj, out var back))
            return;
        var gl = _gl;
        gl.Disable(EnableCap.DepthTest);
        gl.DepthMask(false);
        gl.BindVertexArray(_emptyVao);
        _sky.Use();
        _sky.Set("uInverse", back);
        SetAir(_sky);
        gl.DrawArrays(PrimitiveType.Triangles, 0, 3);
        gl.BindVertexArray(0);
        gl.DepthMask(true);
        gl.Enable(EnableCap.DepthTest);
    }

    /// <summary>The picture of all that is solid and its depth, for the water that is laid over it; false — this card will not have it, and the water looks as it did.</summary>
    private unsafe bool CopyBehind()
    {
        if (_behindBad)
            return false;
        var gl = _gl;
        if (_behindFbo == 0)
        {
            while (gl.GetError() != GLEnum.NoError)
            {
            }
            gl.ActiveTexture(TextureUnit.Texture0);
            (_behindFbo, _behindTex) = ColorTarget(_width, _height, InternalFormat.Srgb8Alpha8, linear: true);
            _behindDepth = gl.GenTexture();
            gl.BindTexture(TextureTarget.Texture2D, _behindDepth);
            gl.TexImage2D(TextureTarget.Texture2D, 0, InternalFormat.DepthComponent24, (uint)_width, (uint)_height, 0, PixelFormat.DepthComponent, PixelType.UnsignedInt, null);
            foreach (var (name, value) in new[]
                     {
                         (TextureParameterName.TextureMinFilter, (int)TextureMinFilter.Nearest), (TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Nearest),
                         (TextureParameterName.TextureWrapS, (int)TextureWrapMode.ClampToEdge), (TextureParameterName.TextureWrapT, (int)TextureWrapMode.ClampToEdge),
                     })
                gl.TexParameter(TextureTarget.Texture2D, name, value);
            gl.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.DepthAttachment, TextureTarget.Texture2D, _behindDepth, 0);
            Blit();
            var wrong = gl.GetError();
            if (gl.CheckFramebufferStatus(FramebufferTarget.Framebuffer) != GLEnum.FramebufferComplete || wrong != GLEnum.NoError)
            {
                _behindBad = true;
                ForgetBehind();
                gl.BindFramebuffer(FramebufferTarget.Framebuffer, _msaaFbo);
                Log.Warn("render", $"Глубина воды: видеокарта не отдаёт картинку под водой ({wrong}), вода будет прежней");
                return false;
            }
        }
        else
            Blit();
        gl.ActiveTexture(TextureUnit.Texture0 + BackUnit);
        gl.BindTexture(TextureTarget.Texture2D, _behindTex);
        gl.ActiveTexture(TextureUnit.Texture0 + DeepUnit);
        gl.BindTexture(TextureTarget.Texture2D, _behindDepth);
        gl.ActiveTexture(TextureUnit.Texture0);
        return true;

        void Blit()
        {
            gl.BindFramebuffer(FramebufferTarget.ReadFramebuffer, _msaaFbo);
            gl.BindFramebuffer(FramebufferTarget.DrawFramebuffer, _behindFbo);
            gl.BlitFramebuffer(0, 0, _width, _height, 0, 0, _width, _height, ClearBufferMask.ColorBufferBit | ClearBufferMask.DepthBufferBit, BlitFramebufferFilter.Nearest);
            gl.BindFramebuffer(FramebufferTarget.Framebuffer, _msaaFbo);
        }
    }

    private void ForgetBehind()
    {
        if (_behindFbo != 0) _gl.DeleteFramebuffer(_behindFbo);
        if (_behindTex != 0) _gl.DeleteTexture(_behindTex);
        if (_behindDepth != 0) _gl.DeleteTexture(_behindDepth);
        _behindFbo = _behindTex = _behindDepth = 0;
    }

    /// <summary>What the water has to know of the camera to find the place behind each of its dots.</summary>
    private void SetLens(Camera camera, bool deep)
    {
        var p = camera.Projection(_width / (float)_height);
        _water.Set("eckZ", new Vector4(p.M33, p.M43, deep ? 1 : 0, 0));
        if (!deep)
            return;
        var up = camera.Up;
        var back = -camera.Forward;
        _water.Set("eckAt", [new Vector4(0, 0, _width, _height)]);
        _water.Set("eckLens", [new Vector4(1 / p.M11, 1 / p.M22, 0, 0)]);
        _water.Set("eckAxes", [new Vector4(Vector3.Normalize(Vector3.Cross(up, back)), 0), new Vector4(up, 0), new Vector4(back, 0)]);
    }
}
