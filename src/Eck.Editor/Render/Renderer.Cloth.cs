using System.Numerics;
using Eck.Core.Diagnostics;
using Eck.Core.Formats.Flb;
using Silk.NET.OpenGL;

namespace Eck.Editor.Render;

/// <summary>
/// Paints the pictures of garments and weapons (<see cref="GarmentPaint"/>) with the game's own programs, as its
/// FUN_100208940 and FUN_1001ebc60 do: for a weapon the shades of its pieces in one map, then colour, normals and gloss
/// (which reads the painted normals); every layer blended over the last through its mask.
/// </summary>
public sealed partial class Renderer
{
    // a piece's place in the pictures: offset and scale; how much of its own picture is drawn
    private const string ClothVertex = """
        out vec2 vrTex;
        uniform vec4 Place;
        uniform vec2 Part;
        void main() {
            vec2 p = vec2(float(gl_VertexID & 1), float((gl_VertexID >> 1) & 1)) * Part;
            vrTex = p;
            gl_Position = vec4((Place.xy + p * Place.zw) * 2.0 - 1.0, 0.0, 1.0);
        }
        """;

    private const string ShadeProgramName = "shademapa";

    /// <summary>Within this distance of the eye (cm) a garment is worth its large pictures; so many of them are kept.</summary>
    private const float LargeWithin = 500f;
    private const int MaxLarge = 24;

    private readonly Dictionary<string, ShaderProgram?> _clothPrograms = new(StringComparer.OrdinalIgnoreCase);
    private readonly LinkedList<GarmentPaint> _large = new();
    private uint _clothFbo;

    /// <summary>Garments and weapons painted so far in this view, and programs of materials that did not build.</summary>
    public int PaintedGarments { get; private set; }
    public int PaintedWeapons { get; private set; }
    public List<string> ClothErrors { get; } = new();

    /// <summary>The program of a pass built for this context; null — it does not build (said once in <see cref="ClothErrors"/>).</summary>
    public ShaderProgram? ClothProgram(string name, string source)
    {
        if (_clothPrograms.TryGetValue(name, out var ready))
            return ready;
        ShaderProgram? program = null;
        try
        {
            program = ShaderProgram.Create(_device, name, ClothVertex, ShaderLibrary.RealNumbers(source));
        }
        catch (InvalidOperationException ex)
        {
            ClothErrors.Add($"{name}: {ex.Message}");
            Log.Warn("render", $"Программа материала {name} не собрана: {ex.Message}");
        }
        _clothPrograms[name] = program;
        return program;
    }

    /// <summary>The garments of these materials that the card has not painted yet.</summary>
    private void PaintNew(Gathering.Group g)
    {
        foreach (var m in g.Model.Materials)
            if (m.Albedo?.Paint is { } garment && !_textures.ContainsKey(garment.Colour))
                Paint(garment, large: false);
        if (g.Own?.Albedo?.Paint is { } own && !_textures.ContainsKey(own.Colour))
            Paint(own, large: false);
    }

    /// <summary>One garment close to the eye gets its large pictures; the one that had them longest gives them back.</summary>
    private void PaintNear(Vector3 eye)
    {
        foreach (var item in _scene.Painted)
        {
            if (!item.Visible)
                continue;
            var (min, max) = item.WorldBounds;
            if (Vector3.DistanceSquared(Vector3.Clamp(eye, min, max), eye) > LargeWithin * LargeWithin)
                continue;
            foreach (var m in item.Model.Materials.Append(item.MaterialOverride))
            {
                if (m?.Albedo?.Paint is not { } garment || _large.Contains(garment) || !_textures.ContainsKey(garment.Colour))
                    continue;
                if (_large.Count >= MaxLarge && _large.First is { } oldest)
                {
                    _large.RemoveFirst();
                    Paint(oldest.Value, large: false);
                }
                Paint(garment, large: true);
                _large.AddLast(garment);
                return;
            }
        }
    }

    /// <summary>Garments whose pictures were let go are no longer large.</summary>
    private void ForgetLarge()
    {
        for (var n = _large.First; n != null;)
        {
            var next = n.Next;
            if (!_textures.ContainsKey(n.Value.Colour))
                _large.Remove(n);
            n = next;
        }
    }

    /// <summary>The three pictures of a garment, painted and kept as textures. Called before a frame, not inside its passes.</summary>
    private void Paint(GarmentPaint garment, bool large)
    {
        var gl = _gl;
        int width = Math.Max(16, large ? garment.Width : garment.Width / 2), height = Math.Max(16, large ? garment.Height : garment.Height / 2);
        foreach (var picture in new[] { garment.Colour, garment.Normals, garment.Gloss })
            if (_textures.Remove(picture, out var before))
                gl.DeleteTexture(before);
        if (_clothFbo == 0)
            _clothFbo = gl.GenFramebuffer();
        // everything read must be on the card before the target is bound
        foreach (var sheet in garment.Sheets)
        {
            TextureOf(sheet.Shade);
            if (sheet.Relief != null)
                TextureOf(sheet.Relief);
            foreach (var layer in sheet.Layers)
            {
                TextureOf(layer.Mask);
                foreach (var pass in new[] { layer.Colour, layer.Normals, layer.Gloss })
                    foreach (var (_, picture) in pass.Pictures)
                        TextureOf(picture);
            }
        }
        if (!_device.IsEs)
            gl.Disable(EnableCap.FramebufferSrgb);
        gl.Disable(EnableCap.DepthTest);
        gl.Disable(EnableCap.CullFace);
        gl.Disable(EnableCap.ScissorTest);
        gl.Enable(EnableCap.Blend);
        gl.BindVertexArray(_emptyVao);
        gl.Viewport(0, 0, (uint)width, (uint)height);
        gl.BindFramebuffer(FramebufferTarget.Framebuffer, _clothFbo);
        uint shades = garment.ShadeProgram is { } joined ? Shades(garment, joined, width, height) : 0;
        gl.BlendFunc(BlendingFactor.SrcAlpha, BlendingFactor.OneMinusSrcAlpha);
        uint colour = Pass(garment, width, height, l => l.Colour, new Vector4(0, 0, 0, 1), shades, 0);
        uint normals = Pass(garment, width, height, l => l.Normals, new Vector4(0.5f, 0.5f, 1, 1), shades, 0);
        uint gloss = Pass(garment, width, height, l => l.Gloss, new Vector4(0, 0.01f, 0, 1), shades, normals);
        gl.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, TextureTarget.Texture2D, 0, 0);
        gl.BindFramebuffer(FramebufferTarget.Framebuffer, 0);
        gl.BindVertexArray(0);
        gl.Disable(EnableCap.Blend);
        gl.Enable(EnableCap.DepthTest);
        if (shades != 0)
            gl.DeleteTexture(shades);
        _textures[garment.Colour] = colour;
        _textures[garment.Normals] = normals;
        _textures[garment.Gloss] = gloss;
        // its own shades, reliefs and masks have served; the patterns of the materials are shared and stay
        foreach (var sheet in garment.Sheets)
        {
            ForgetTexture(sheet.Shade);
            if (sheet.Relief != null)
                ForgetTexture(sheet.Relief);
            foreach (var layer in sheet.Layers)
                ForgetTexture(layer.Mask);
        }
        if (garment.ShadeProgram == null)
            PaintedGarments++;
        else
            PaintedWeapons++;
        var error = gl.GetError();
        if (error != GLEnum.NoError)
            Log.Warn("render", $"Одежда {garment.Key}: ошибка OpenGL {error}");
    }

    /// <summary>A picture to paint, bound as the target and cleared.</summary>
    private unsafe uint Target(int width, int height, InternalFormat format, PixelFormat pixels, Vector4 clear)
    {
        var gl = _gl;
        uint target = gl.GenTexture();
        gl.ActiveTexture(TextureUnit.Texture0);
        gl.BindTexture(TextureTarget.Texture2D, target);
        gl.TexImage2D(TextureTarget.Texture2D, 0, format, (uint)width, (uint)height, 0, pixels, PixelType.UnsignedByte, null);
        gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMinFilter, (int)TextureMinFilter.LinearMipmapLinear);
        gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureMagFilter, (int)TextureMagFilter.Linear);
        gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapS, (int)TextureWrapMode.Repeat);
        gl.TexParameter(TextureTarget.Texture2D, TextureParameterName.TextureWrapT, (int)TextureWrapMode.Repeat);
        if (_device.Anisotropy)
            gl.TexParameter(TextureTarget.Texture2D, (TextureParameterName)0x84FE, Math.Min(8f, _device.MaxAnisotropy));
        gl.BindTexture(TextureTarget.Texture2D, 0);
        gl.FramebufferTexture2D(FramebufferTarget.Framebuffer, FramebufferAttachment.ColorAttachment0, TextureTarget.Texture2D, target, 0);
        gl.ClearColor(clear.X, clear.Y, clear.Z, clear.W);
        gl.Clear(ClearBufferMask.ColorBufferBit);
        return target;
    }

    private void BindUnit(int unit, uint texture)
    {
        _gl.ActiveTexture(TextureUnit.Texture0 + unit);
        _gl.BindTexture(TextureTarget.Texture2D, texture);
    }

    private void Finish(uint target)
    {
        for (int unit = 0; unit < 8; unit++)
            BindUnit(unit, 0);
        _gl.ActiveTexture(TextureUnit.Texture0);
        _gl.BindTexture(TextureTarget.Texture2D, target);
        _gl.GenerateMipmap(TextureTarget.Texture2D);
        _gl.BindTexture(TextureTarget.Texture2D, 0);
    }

    private void Place(ShaderProgram program, PaintSheet sheet)
    {
        program.Set("Place", new Vector4(sheet.Offset, sheet.Scale.X, sheet.Scale.Y));
        program.Set("Part", new Vector2(sheet.Width, 1f));
    }

    /// <summary>The shades of a weapon's pieces in one map: side by side, cuts over the pieces they are cut into.</summary>
    private uint Shades(GarmentPaint garment, string source, int width, int height)
    {
        var gl = _gl;
        uint target = Target(width, height, InternalFormat.R8, PixelFormat.Red, new Vector4(1, 1, 1, 0));
        if (ClothProgram(ShadeProgramName, source) is { } program)
        {
            gl.BlendFunc(BlendingFactor.One, BlendingFactor.SrcAlpha);
            program.Use();
            program.Set("Tex0", 0);
            program.Set("Tex1", 1);
            foreach (var sheet in garment.Sheets)
            {
                BindUnit(0, TextureOf(sheet.Shade));
                BindUnit(1, sheet.Use != ShadeUse.Darkens && sheet.Layers.Count > 0 ? TextureOf(sheet.Layers[0].Mask) : _white);
                program.Set("BMsk", sheet.Use switch { ShadeUse.Replaces => new Vector2(1, 1), ShadeUse.Covers => new Vector2(1, 0), _ => Vector2.Zero });
                Place(program, sheet);
                gl.DrawArrays(PrimitiveType.TriangleStrip, 0, 4);
            }
        }
        Finish(target);
        return target;
    }

    private uint Pass(GarmentPaint garment, int width, int height, Func<PaintLayer, PaintPass> which, Vector4 clear, uint shades, uint paintedNormals)
    {
        var gl = _gl;
        uint target = Target(width, height, InternalFormat.Rgba8, PixelFormat.Rgba, clear);
        // the picture's own alpha stays 1: only its colours are blended
        gl.ColorMask(true, true, true, false);
        foreach (var sheet in garment.Sheets)
        {
            uint shade = shades != 0 ? shades : TextureOf(sheet.Shade);
            uint relief = sheet.Relief != null ? TextureOf(sheet.Relief) : _flatNormal;
            // in one map of shades a piece reads its own place
            var inShades = shades != 0 ? new Vector4(sheet.Scale.X, sheet.Scale.Y, sheet.Offset.X, sheet.Offset.Y) : new Vector4(1f, 1f, 0f, 0f);
            foreach (var layer in sheet.Layers)
            {
                var pass = which(layer);
                if (ClothProgram(pass.Program, pass.Source) is not { } program)
                {
                    garment.Error = $"программа {pass.Program} не собрана";
                    continue;
                }
                program.Use();
                for (int unit = 0; unit < 8; unit++)
                    program.Set("Tex" + unit, unit);
                program.Set("Nrm", 7);
                BindUnit(0, shade);
                BindUnit(1, TextureOf(layer.Mask));
                BindUnit(2, relief);
                foreach (var (unit, picture) in pass.Pictures)
                    BindUnit(unit, TextureOf(picture));
                if (paintedNormals != 0)
                    BindUnit(7, paintedNormals);
                Place(program, sheet);
                // the patterns run by the full size of the pictures, whatever size is painted
                float across = garment.Width * sheet.Scale.X, down = garment.Height * sheet.Scale.Y;
                program.Set("MatTile", new Vector4(across / layer.TileSize.X, down / layer.TileSize.Y, garment.MaterialOffset.X, garment.MaterialOffset.Y));
                program.Set("DmgTile", new Vector4(across / 1024f, down / 1024f, garment.DamageOffset.X, garment.DamageOffset.Y));
                bool stretched = program.Location("UVScale") >= 0;
                if (stretched)
                    program.Set("UVScale", sheet.Stretch);
                program.Set("ShdTile", stretched ? inShades with { Y = inShades.Y * sheet.Stretch } : inShades);
                program.Set("NrmTile", new Vector4(sheet.Scale.X, sheet.Scale.Y, sheet.Offset.X, sheet.Offset.Y));
                program.Set("MatCol", layer.Dye);
                program.Set("Damage", garment.Damage);
                program.Set("Dirt", garment.Dirt);
                program.Set("Quality", garment.Quality);
                gl.DrawArrays(PrimitiveType.TriangleStrip, 0, 4);
            }
        }
        gl.ColorMask(true, true, true, true);
        Finish(target);
        return target;
    }

    private void DisposeCloth()
    {
        foreach (var p in _clothPrograms.Values)
            p?.Dispose();
        _clothPrograms.Clear();
        _large.Clear();
        if (_clothFbo != 0)
            _gl.DeleteFramebuffer(_clothFbo);
        _clothFbo = 0;
    }
}
