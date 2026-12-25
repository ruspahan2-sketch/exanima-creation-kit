using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Diagnostics;
using Eck.Core.Formats.Rfc;
using Eck.Core.IO;
using Eck.Core.Models;

namespace Eck.Core.Projects;

/// <summary>
/// Converts scenes of format 1 (stage 1: the bottom centre of the model's file-space bounds stood at the position)
/// to the current format (the object origin of a level placement stands at the position), keeping every object
/// where it was on screen.
/// </summary>
public static class SceneUpgrade
{
    /// <summary>
    /// Upgrades <paramref name="scene"/> in place. <paramref name="readModel"/> reads an object's model file.
    /// Returns the number of objects whose model could not be read (they keep their numbers).
    /// </summary>
    public static int ToCurrent(SceneDocument scene, Func<AssetPath, RfcFile> readModel)
    {
        if (scene.Format >= SceneDocument.CurrentFormat)
            return 0;
        int failed = 0;
        foreach (var o in scene.Objects)
        {
            RfcFile rfc;
            try
            {
                rfc = readModel(o.AssetRef ?? throw new InvalidDataException("нет ссылки на ресурс"));
            }
            catch (Exception ex) when (ex is IOException or EckFormatException or InvalidDataException or KeyNotFoundException)
            {
                failed++;
                Log.Warn("scene", $"«{o.Name}»: модель не прочитана ({ex.Message}) — положение оставлено как было");
                continue;
            }
            var (pos, rot, scale) = SceneTransform.Decompose(FromFormat1(o, rfc));
            o.PositionV = pos;
            o.RotationV = rot;
            o.ScaleV = scale;
        }
        Log.Info("scene", $"Сцена «{scene.Name}» переведена из формата {scene.Format} в {SceneDocument.CurrentFormat}" +
                          (failed > 0 ? $" (не пересчитано объектов: {failed})" : ""));
        scene.Format = SceneDocument.CurrentFormat;
        scene.Space = SceneDocument.SpaceText;
        return failed;
    }

    /// <summary>
    /// Format 1 put a file-space vertex v at (v − pivot)·M1 + P1; with v = u·W (u in object space, W = the root
    /// node's matrix) that is u·(W·M1) + (W.t − pivot)·M1 + P1 — the object's new matrix.
    /// </summary>
    public static Matrix4x4 FromFormat1(SceneObject o, RfcFile rfc)
    {
        var file = ModelBuilder.Build(rfc);
        var pivot = new Vector3(file.Center.X, file.BoundsMin.Y, file.Center.Z);
        var root = rfc.Nodes.FirstOrDefault(n => n.Parent == 0)?.LocalMatrix ?? Matrix4x4.Identity;
        var m1 = SceneTransform.Compose(Vector3.Zero, o.RotationV, o.ScaleV);
        var linear = root;
        linear.Translation = Vector3.Zero;
        var result = linear * m1;
        result.Translation = Vector3.Transform(root.Translation - pivot, m1) + o.PositionV;
        return result;
    }
}
