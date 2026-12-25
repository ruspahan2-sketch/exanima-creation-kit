using Silk.NET.OpenGL;

namespace Eck.Editor.Render;

/// <summary>Pictures read back from the card (0.9.58): the export wants them all alike — compressed ones, and those the card painted itself.</summary>
public sealed partial class Renderer
{
    private const string ReadFragment = """
        in vec2 vUv;
        uniform sampler2D uTex;
        out vec4 oColor;
        void main() {
            oColor = textureLod(uTex, vUv, 0.0);
        }
        """;

    private ShaderProgram? _read;

    /// <summary>The pixels of a picture, RGBA, rows from the bottom as the game keeps them; a garment's or a weapon's is painted large for it. Call it in this renderer's context.</summary>
    public unsafe (int Width, int Height, byte[] Rgba)? ReadPicture(CpuTexture t)
    {
        var gl = _gl;
        int width = t.Width, height = t.Height;
        if (t.Paint is { } garment)
        {
            if (!_textures.ContainsKey(t) || !_large.Contains(garment))
            {
                Paint(garment, large: true);
                _large.AddLast(garment);
            }
            (width, height) = (Math.Max(16, garment.Width), Math.Max(16, garment.Height));
        }
        uint id = TextureOf(t);
        if (id == 0)
            return null;
        _read ??= ShaderProgram.Create(_device, "read", Shaders.CopyVertex, ReadFragment);
        uint target = gl.GenTexture(), frame = gl.GenFramebuffer();
        gl.ActiveTexture(TextureUnit.Texture0);
        gl.BindTexture(TextureTarget.Texture2D, target);
        gl.TexImage2D(TextureTarget.Texture2D, 0, InternalFormat.Rgba8, (uint)width, (uint)height, 0, PixelFormat.Rgba, PixelType.UnsignedByte, null);
        gl.BindFramebuffer(FramebufferTarget.Framebuffer, frame);
        gl.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, TextureTarget.Texture2D, target, 0);
        if (!_device.IsEs)
            gl.Disable(EnableCap.FramebufferSrgb);
        gl.Disable(EnableCap.DepthTest);
        gl.Disable(EnableCap.Blend);
        SetCulling(false);
        gl.Disable(EnableCap.CullFace);
        gl.Viewport(0, 0, (uint)width, (uint)height);
        _read.Use();
        _read.Set("uTex", 0);
        gl.BindTexture(TextureTarget.Texture2D, id);
        gl.BindVertexArray(_emptyVao);
        gl.DrawArrays(PrimitiveType.Triangles, 0, 3);
        gl.BindVertexArray(0);
        var data = new byte[width * height * 4];
        gl.PixelStore(PixelStoreParameter.PackAlignment, 1);
        fixed (byte* p = data)
            gl.ReadPixels(0, 0, (uint)width, (uint)height, PixelFormat.Rgba, PixelType.UnsignedByte, p);
        gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
        gl.BindTexture(TextureTarget.Texture2D, 0);
        gl.DeleteFramebuffer(frame);
        gl.DeleteTexture(target);
        gl.UseProgram(0);
        gl.Enable(EnableCap.DepthTest);
        return gl.GetError() == GLEnum.NoError ? (width, height, data) : null;
    }
}
