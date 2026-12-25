using System.Numerics;
using Eck.Core.Diagnostics;
using Silk.NET.OpenGL;

namespace Eck.Editor.Render;

/// <summary>The OpenGL (or OpenGL ES through ANGLE) context of one view: the API and what it supports.</summary>
public sealed class GlDevice
{
    private readonly HashSet<string> _extensions = new(StringComparer.Ordinal);

    public GlDevice(GL gl, bool isEs)
    {
        Gl = gl;
        IsEs = isEs;
        Version = gl.GetStringS(StringName.Version) ?? "";
        Renderer = gl.GetStringS(StringName.Renderer) ?? "";
        gl.GetInteger(GetPName.NumExtensions, out int n);
        for (uint i = 0; i < n; i++)
            _extensions.Add(gl.GetStringS(StringName.Extensions, i) ?? "");
        S3tc = Has("GL_EXT_texture_compression_s3tc")
               || (Has("GL_EXT_texture_compression_dxt1") && Has("GL_ANGLE_texture_compression_dxt5"));
        Rgtc = !isEs || Has("GL_EXT_texture_compression_rgtc");
        Anisotropy = Has("GL_EXT_texture_filter_anisotropic") || Has("GL_ARB_texture_filter_anisotropic");
        if (Anisotropy)
            MaxAnisotropy = gl.GetFloat((GetPName)0x84FF);
        gl.GetInteger((GetPName)0x8D57, out int samples); // GL_MAX_SAMPLES
        MaxSamples = Math.Max(1, samples);
    }

    public GL Gl { get; }
    public bool IsEs { get; }
    public string Version { get; }
    public string Renderer { get; }
    public bool S3tc { get; }
    public bool Rgtc { get; }
    public bool Anisotropy { get; }
    public float MaxAnisotropy { get; }
    public int MaxSamples { get; }

    public GpuCaps Caps => new(S3tc, Rgtc);

    public bool Has(string extension) => _extensions.Contains(extension);

    /// <summary>GLSL header: ES 3.00 for ANGLE, 3.30 core for desktop OpenGL; the shader bodies are the same.</summary>
    public string ShaderHeader => IsEs
        ? "#version 300 es\nprecision highp float;\nprecision highp int;\nprecision highp sampler2D;\nprecision highp samplerCubeShadow;\n"
        : "#version 330 core\n";

    public string Describe() => $"{Renderer} · {Version} · DXT {(S3tc ? "да" : "нет")} · RGTC {(Rgtc ? "да" : "нет")} · MSAA до {MaxSamples}";
}

/// <summary>A linked shader program with cached uniform locations.</summary>
public sealed class ShaderProgram : IDisposable
{
    private readonly GL _gl;
    private readonly Dictionary<string, int> _uniforms = new(StringComparer.Ordinal);

    private ShaderProgram(GL gl, uint handle)
    {
        _gl = gl;
        Handle = handle;
    }

    public uint Handle { get; private set; }

    public static ShaderProgram Create(GlDevice device, string name, string vertex, string fragment)
    {
        var gl = device.Gl;
        uint vs = Compile(gl, ShaderType.VertexShader, device.ShaderHeader + vertex, name);
        uint fs = Compile(gl, ShaderType.FragmentShader, device.ShaderHeader + fragment, name);
        uint program = gl.CreateProgram();
        gl.AttachShader(program, vs);
        gl.AttachShader(program, fs);
        gl.LinkProgram(program);
        gl.GetProgram(program, ProgramPropertyARB.LinkStatus, out int ok);
        gl.DetachShader(program, vs);
        gl.DetachShader(program, fs);
        gl.DeleteShader(vs);
        gl.DeleteShader(fs);
        if (ok == 0)
        {
            var log = gl.GetProgramInfoLog(program);
            gl.DeleteProgram(program);
            throw new InvalidOperationException($"Шейдер {name}: ошибка сборки: {log}");
        }
        return new ShaderProgram(gl, program);
    }

    private static uint Compile(GL gl, ShaderType type, string source, string name)
    {
        uint shader = gl.CreateShader(type);
        gl.ShaderSource(shader, source);
        gl.CompileShader(shader);
        gl.GetShader(shader, ShaderParameterName.CompileStatus, out int ok);
        if (ok == 0)
        {
            var log = gl.GetShaderInfoLog(shader);
            gl.DeleteShader(shader);
            Log.Error("render", $"Шейдер {name} ({type}) не собран:\n{log}");
            throw new InvalidOperationException($"Шейдер {name} ({type}): {log}");
        }
        return shader;
    }

    public void Use() => _gl.UseProgram(Handle);

    public int Location(string name)
    {
        if (!_uniforms.TryGetValue(name, out int loc))
        {
            loc = _gl.GetUniformLocation(Handle, name);
            _uniforms[name] = loc;
        }
        return loc;
    }

    public void Set(string name, int v) => _gl.Uniform1(Location(name), v);
    public void Set(string name, float v) => _gl.Uniform1(Location(name), v);
    public void Set(string name, Vector2 v) => _gl.Uniform2(Location(name), v.X, v.Y);
    public void Set(string name, Vector3 v) => _gl.Uniform3(Location(name), v.X, v.Y, v.Z);
    public void Set(string name, Vector4 v) => _gl.Uniform4(Location(name), v.X, v.Y, v.Z, v.W);

    /// <summary>System.Numerics matrices go up as stored: GLSL then sees the transpose, so "M * v" in the shader equals "v · M" here.</summary>
    public unsafe void Set(string name, Matrix4x4 m) => _gl.UniformMatrix4(Location(name), 1, false, (float*)&m);

    public unsafe void Set(string name, ReadOnlySpan<float> values)
    {
        if (values.Length == 0)
            return;
        fixed (float* p = values)
            _gl.Uniform1(Location(name), (uint)values.Length, p);
    }

    public unsafe void Set(string name, ReadOnlySpan<Vector4> values)
    {
        if (values.Length == 0)
            return;
        fixed (Vector4* p = values)
            _gl.Uniform4(Location(name), (uint)values.Length, (float*)p);
    }

    public void Dispose()
    {
        if (Handle != 0)
            _gl.DeleteProgram(Handle);
        Handle = 0;
    }
}
