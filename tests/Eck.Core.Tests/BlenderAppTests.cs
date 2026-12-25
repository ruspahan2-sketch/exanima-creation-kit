using System.Diagnostics;
using System.Numerics;
using Eck.Core.Export;
using Eck.Core.Models;

namespace Eck.Core.Tests;

/// <summary>To Blender and back (user's point 38, 0.9.58).</summary>
public class BlenderAppTests
{
    [Fact]
    public void A_scene_of_objects_is_written_with_names_places_and_materials()
    {
        using var t = new TempDir();
        // a triangle a metre tall, uv from the bottom
        float[] vertices = [0, 0, 0, 0, 0, 1, 0, 0, 100, 0, 0, 0, 0, 1, 1, 0, 0, 100, 0, 0, 0, 1, 0, 1];
        var picture = new ExportImage("доска", TextureExport.EncodePng([255, 0, 0, 255], 1, 1));
        var wood = new ExportMaterial { Name = "дерево", BaseColor = picture, Normal = picture, Rough = 0.4f };
        var glow = new ExportMaterial { Name = "уголь", Glow = new Vector3(3, 1, 0), Color = new Vector4(0.5f, 0.5f, 0.5f, 1) };
        var mesh = new ExportMesh("треугольник", vertices, [(wood, new uint[] { 0, 1, 2 }), (glow, new uint[] { 2, 1, 0 })]);
        var file = t.Sub("a/сцена.glb");
        var r = SceneExport.SaveGlb([new ExportNode("стул", Matrix4x4.CreateRotationY(1) * Matrix4x4.CreateTranslation(300, 0, 0), null,
            [new ExportNode("ножка", Matrix4x4.CreateTranslation(0, 50, 0), mesh, []), new ExportNode("ножка 2", Matrix4x4.CreateTranslation(0, 150, 0), mesh, [])])], file);
        Assert.Equal((3, 4, 1), (r.Objects, r.Triangles, r.Pictures));
        var read = GltfFile.Read(file);
        Assert.Equal(4, read.Triangles.Count);
        var p = read.Positions.ToList();
        Assert.Equal(0.5f, p.Min(v => v.Y), 3);
        Assert.Equal(2.5f, p.Max(v => v.Y), 3);
        Assert.Equal(3f, p.Min(v => v.X), 3);
        Assert.Contains("ножка 2", System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(file)));
    }

    [SkippableFact]
    public void A_blend_is_read_by_blender_itself()
    {
        Skip.If(BlenderApp.Find() is null, "Blender не установлен");
        using var t = new TempDir();
        var blend = t.Sub("Каравай.blend");
        var start = new ProcessStartInfo(BlenderApp.Find()!) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in new[] { "--background", "--factory-startup", "--python-expr",
                     $"import bpy; o=bpy.context.object; o.scale=(0.1,0.05,0.04); o.location=(0,0,0.04); bpy.ops.wm.save_as_mainfile(filepath=r'{blend}')" })
            start.ArgumentList.Add(a);
        using (var p = Process.Start(start)!)
        {
            p.StandardOutput.ReadToEndAsync();
            p.StandardError.ReadToEndAsync();
            Assert.True(p.WaitForExit(60_000));
        }
        string glb;
        using (var ready = new BlenderApp.Ready(blend))
        {
            glb = ready.File;
            Assert.Equal("Каравай.glb", Path.GetFileName(glb));
            var model = ModelFiles.Read(glb);
            Assert.Equal(12, model.Triangles.Count);
            // Blender's Z is the game's up
            Assert.Equal(0.08f, model.Positions.Max(v => v.Y) - model.Positions.Min(v => v.Y), 3);
        }
        Assert.False(File.Exists(glb));
        // any other file is read as it is
        using var plain = new BlenderApp.Ready("x.glb");
        Assert.Equal("x.glb", plain.File);
    }
}
