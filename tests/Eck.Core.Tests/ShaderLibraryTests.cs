using Eck.Core.Assets;
using Eck.Core.Characters;
using Eck.Core.Formats.Flb;
using Xunit.Abstractions;

namespace Eck.Core.Tests;

/// <summary>The game's shader libraries and the materials that name their programs (0.9.46).</summary>
public class ShaderLibraryTests(ITestOutputHelper output)
{
    [SkippableFact]
    public void Every_template_of_the_game_reads_as_text()
    {
        using var game = GameData.Open(RealGame.Require());
        var textures = ShaderLibrary.Load(game, ShaderLibrary.Textures);
        var shading = ShaderLibrary.Load(game, ShaderLibrary.Shading);
        output.WriteLine($"textures.flb {textures.Names.Count}, shading.flb {shading.Names.Count}");
        Assert.Equal((61, 54), (textures.Names.Count, shading.Names.Count));
        foreach (var library in new[] { textures, shading })
            foreach (var name in library.Names)
                Assert.All(library[name]!, c => Assert.True(c is '\n' or '\r' or '\t' or >= ' ' and < (char)127, $"{name}: код {(int)c}"));
    }

    [SkippableFact]
    public void The_programs_and_pictures_of_all_25_materials_are_in_the_game()
    {
        using var game = GameData.Open(RealGame.Require());
        var library = ShaderLibrary.Load(game, ShaderLibrary.Textures);
        Assert.Equal(Enumerable.Range(1, 25), ProcMaterials.All.Keys.OrderBy(k => k));
        foreach (var m in ProcMaterials.All.Values)
        {
            foreach (var program in new[] { m.ColourProgram, m.GlossProgram, m.NormalProgram })
            {
                var text = library[program];
                Assert.True(text != null, $"{m.Name}: нет программы {program}");
                var expanded = ShaderLibrary.Expand(text!, _ => false);
                Assert.True(expanded != null, $"{m.Name}: {program} не раскрывается");
                Assert.DoesNotContain("{?", expanded);
                Assert.Contains("void main()", expanded);
            }
            Assert.All(m.ColourPictures.Concat(m.GlossPictures).Concat(m.NormalPictures).Distinct(),
                p => Assert.True(game.FindTextureFile(p + ".rfi") != null, $"{m.Name}: нет картинки {p}"));
        }
        for (int cls = 1; cls <= 15; cls++)
            Assert.True(ProcMaterials.All.ContainsKey(ProcMaterials.FirstOfClass(cls)));
        Assert.Equal(0, ProcMaterials.FirstOfClass(16));
    }

    [Fact]
    public void Templates_expand_and_whole_numbers_become_real()
    {
        const string t = "a{?X?}b{?Y?}c{?ELSE?}d{?END?}e{?ELSE?}f{?END?}g";
        Assert.Equal("abceg", ShaderLibrary.Expand(t, _ => true));
        Assert.Equal("abdeg", ShaderLibrary.Expand(t, m => m == "X"));
        Assert.Equal("afg", ShaderLibrary.Expand(t, _ => false));
        Assert.Null(ShaderLibrary.Expand("{?X?}a", _ => true));
        Assert.Null(ShaderLibrary.Expand("a{%i%}", _ => true));
        Assert.Equal("a = shd * -2.0 + 4.0;", ShaderLibrary.RealNumbers("a = shd * -2 + 4;"));
        Assert.Equal("b = 1.0 - v0[2] * 0.5 / 3.0;", ShaderLibrary.RealNumbers("b = 1.0 - v0[2] * 0.5 / 3;"));
        Assert.Equal("s = textureOffset(Tex5, vrTex, ivec2(-1, 1)).x;", ShaderLibrary.RealNumbers("s = textureOffset(Tex5, vrTex, ivec2(-1, 1)).x;"));
    }
}
