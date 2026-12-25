using System.Numerics;
using Silk.NET.OpenGL;

namespace Eck.Editor.Render;

/// <summary>The ground of a level (0.9.70): its tiles are models with shares of materials in their corners, drawn by the shader of surfaces made over for that.</summary>
public sealed partial class Renderer
{
    private readonly ShaderProgram _ground;
    private readonly Dictionary<GroundSet, (uint Colours, uint Reliefs)> _groundSets = [];

    private unsafe uint Stack(IReadOnlyList<byte[]> pictures, int side)
    {
        var gl = _gl;
        uint id = gl.GenTexture();
        gl.ActiveTexture(TextureUnit.Texture0);
        gl.BindTexture(TextureTarget.Texture2DArray, id);
        gl.PixelStore(PixelStoreParameter.UnpackAlignment, 4);
        int count = Math.Max(1, pictures.Count);
        gl.TexImage3D(TextureTarget.Texture2DArray, 0, InternalFormat.Rgba8, (uint)side, (uint)side, (uint)count, 0, PixelFormat.Rgba, PixelType.UnsignedByte, null);
        for (int i = 0; i < pictures.Count; i++)
            fixed (byte* p = pictures[i])
                gl.TexSubImage3D(TextureTarget.Texture2DArray, 0, 0, 0, i, (uint)side, (uint)side, 1, PixelFormat.Rgba, PixelType.UnsignedByte, p);
        gl.GenerateMipmap(TextureTarget.Texture2DArray);
        gl.TexParameter(TextureTarget.Texture2DArray, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.LinearMipmapLinear);
        gl.TexParameter(TextureTarget.Texture2DArray, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
        gl.TexParameter(TextureTarget.Texture2DArray, TextureParameterName.TextureWrapS, (int)TextureWrapMode.Repeat);
        gl.TexParameter(TextureTarget.Texture2DArray, TextureParameterName.TextureWrapT, (int)TextureWrapMode.Repeat);
        if (_device.Anisotropy)
            gl.TexParameter(TextureTarget.Texture2DArray, (TextureParameterName)0x84FE, Math.Min(8f, _device.MaxAnisotropy));
        gl.BindTexture(TextureTarget.Texture2DArray, 0);
        return id;
    }

    /// <summary>The program of the ground takes the pictures and the numbers of a palette.</summary>
    private void UseGround(GroundSet set)
    {
        if (!_groundSets.TryGetValue(set, out var stacks))
            _groundSets[set] = stacks = (Stack(set.Colours, GroundSet.ColourSide), Stack(set.Reliefs, GroundSet.ReliefSide));
        _ground.Use();
        _gl.ActiveTexture(TextureUnit.Texture0);
        _gl.BindTexture(TextureTarget.Texture2DArray, stacks.Colours);
        _gl.ActiveTexture(TextureUnit.Texture1);
        _gl.BindTexture(TextureTarget.Texture2DArray, stacks.Reliefs);
        _ground.Set("uGroundTint", set.Tints);
        _ground.Set("uGroundEdge", set.Edges);
        _ground.Set("uGroundMore", set.Mores);
    }

    /// <summary>The shares of a tile's corners and which materials they are of, as the shader takes them.</summary>
    private static float[] SharesOf(CpuModel model)
    {
        var (shares, kinds) = (model.Shares!, model.Kinds!);
        var data = new float[shares.Length * 5];
        for (int i = 0; i < shares.Length; i++)
        {
            shares[i].CopyTo(data, i * 5);
            data[i * 5 + 4] = BitConverter.UInt32BitsToSingle(kinds[i]);
        }
        return data;
    }

    /// <summary>Tiles whose place other ones have taken (a stroke of the brush) leave the GPU.</summary>
    private void DropRetired(RenderWorld world)
    {
        var gone = world.TakeRetired();
        if (gone.Count > 0)
            _scene.Forget(gone);
        foreach (var model in gone)
            if (_models.Remove(model, out var gpu))
                Free(gpu);
        // the pictures of a set nothing is painted with any more
        if (gone.Count > 0)
            foreach (var set in _groundSets.Keys.Where(s => !world.Items.Exists(i => i.Model.Ground == s)).ToList())
                DropSet(set);
    }

    private void DropSet(GroundSet set)
    {
        if (!_groundSets.Remove(set, out var stacks))
            return;
        _gl.DeleteTexture(stacks.Colours);
        _gl.DeleteTexture(stacks.Reliefs);
    }

    private void ForgetGround()
    {
        foreach (var set in _groundSets.Keys.ToList())
            DropSet(set);
    }
}
