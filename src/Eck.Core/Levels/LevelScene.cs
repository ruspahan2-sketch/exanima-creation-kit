using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Diagnostics;
using Eck.Core.Formats.Rfc;
using Eck.Core.IO;
using Eck.Core.Projects;

namespace Eck.Core.Levels;

/// <summary>
/// Game level ↔ editor scene. A level file (RFC with a placements chunk, Resource.rpk/*.rfc) keeps walls and floors
/// (grid 0x3DED), its own meshes and lights, the object base and the environment; the editor edits only the
/// placements — library objects of Objlib.rpk with a matrix each. The export writes the scene's objects as the
/// placements of the source file and leaves every other chunk byte for byte.
/// </summary>
public static class LevelScene
{
    /// <summary>The only package level placements refer to (checked: all 79 935 placements of the game).</summary>
    public const string Library = "Objlib.rpk";

    public static bool IsLevel(RfcFile rfc) => rfc.Chunks.Any(c => c.Type == RfcChunkTypes.Placements) || rfc.IsLevel;

    /// <summary>
    /// Builds a scene from a level. <paramref name="findEntry"/> maps a stored object name to the Objlib.rpk entry
    /// name (case-insensitive lookup), null when the library has no such object.
    /// </summary>
    public static SceneDocument Import(RfcFile level, AssetPath source, string sceneName, Func<string, string?> findEntry)
    {
        var chunk = PlacementsOf(level, source);
        var scene = new SceneDocument { Name = sceneName, Level = new SceneLevel { Source = source.ToString() } };
        int missing = 0, broken = 0;
        foreach (var p in chunk?.Items ?? [])
        {
            var entry = findEntry(p.Name.Text);
            if (entry == null)
                missing++;
            if (!p.Matrix.All(float.IsFinite))
                broken++;
            var (pos, rot, scale) = PoseOf(p.Matrix);
            var game = new ScenePlacement
            {
                Flags = p.Flags,
                Unknown68 = p.Unknown68,
                Unknown72 = p.Unknown72,
                Matrix = (float[])p.Matrix.Clone(),
            };
            var plain = Name16.IsValid(entry ?? p.Name.Text, out _) ? Name16.From(entry ?? p.Name.Text) : default;
            if (!plain.Raw.SequenceEqual(p.Name.Raw))
                game.NameRaw = Convert.ToHexString(p.Name.Raw);
            if (p.SubChunks.Count > 0)
                game.SubChunks = p.SubChunks.Select(c => new SceneRawChunk { Type = c.Type, Data = Convert.ToBase64String(c.Data) }).ToList();
            scene.Objects.Add(new SceneObject
            {
                Name = entry ?? p.Name.Text,
                Asset = new AssetPath(Library, entry ?? p.Name.Text).ToString(),
                PositionV = pos,
                RotationV = rot,
                ScaleV = scale,
                Game = game,
            });
        }
        if (missing > 0)
            Log.Warn("level", $"{source}: {missing} объектов не найдены в {Library} (оставлены с исходными именами)");
        if (broken > 0)
        {
            Log.Warn("level", $"{source}: объектов с испорченной матрицей (NaN) в файле игры: {broken} — в редакторе они " +
                              "показаны без поворота, в уровень пишутся как были, пока их не менять");
        }
        Log.Info("level", $"Уровень {source} → сцена «{sceneName}»: {scene.Objects.Count} объектов");
        return scene;
    }

    /// <summary>
    /// Writes the scene's objects as the placements of <paramref name="sourceLevel"/> (the bytes of the scene's
    /// source file). Objects must come from Objlib.rpk. Throws <see cref="InvalidDataException"/> listing the objects
    /// that cannot be written.
    /// </summary>
    public static byte[] Export(SceneDocument scene, byte[] sourceLevel)
    {
        var level = RfcReader.Parse(sourceLevel);
        var source = scene.Level?.SourceRef;
        var chunk = PlacementsOf(level, source);
        if (chunk == null && scene.Objects.Count == 0)
            return RfcWriter.Write(level);
        if (chunk == null)
        {
            chunk = new RfcPlacementsChunk();
            // arenao4.rfc has no placements: put the chunk where the other levels have it (before the object base).
            int at = level.Chunks.FindIndex(c => c.Type is RfcChunkTypes.ObjectDb or RfcChunkTypes.Environment);
            level.Chunks.Insert(at < 0 ? level.Chunks.Count : at, chunk);
            Log.Warn("level", $"{source}: в исходном уровне нет блока расстановки — добавлен новый (не проверено в игре)");
        }
        var problems = new List<string>();
        chunk.Items.Clear();
        foreach (var o in scene.Objects)
        {
            var p = ToPlacement(o, out var problem);
            if (p == null)
                problems.Add($"«{o.Name}»: {problem}");
            else
                chunk.Items.Add(p);
        }
        if (problems.Count > 0)
        {
            throw new InvalidDataException($"Уровень не собран — объекты, которые нельзя записать ({problems.Count}):\n  " +
                                           string.Join("\n  ", problems.Take(20)) + (problems.Count > 20 ? "\n  …" : ""));
        }
        return RfcWriter.Write(level);
    }

    /// <summary>Converts one scene object; null with a reason when it cannot be a placement.</summary>
    public static RfcPlacement? ToPlacement(SceneObject o, out string problem)
    {
        problem = "";
        var asset = o.AssetRef;
        if (asset == null || asset.Value.Inner != null || !string.Equals(asset.Value.Package, Library, StringComparison.OrdinalIgnoreCase))
        {
            problem = $"в уровень можно ставить только объекты библиотеки {Library} (а это {o.Asset})";
            return null;
        }
        var entry = asset.Value.Entry;
        if (!Name16.IsValid(entry, out var nameProblem))
        {
            problem = nameProblem;
            return null;
        }
        var g = o.Game;
        var name = Name16.From(entry);
        if (g?.NameRaw is { Length: Name16.Size * 2 } hex)
        {
            try
            {
                var stored = Name16.FromRaw(Convert.FromHexString(hex));
                if (string.Equals(stored.Text, entry, StringComparison.OrdinalIgnoreCase))
                    name = stored;
            }
            catch (FormatException)
            {
                // broken hex in a hand-edited file: write the plain name
            }
        }
        var p = new RfcPlacement
        {
            Flags = g?.Flags ?? 0,
            Name = name,
            Unknown68 = g?.Unknown68 ?? 0,
            Unknown72 = g?.Unknown72 ?? 0,
            Matrix = MatrixOf(o),
        };
        foreach (var c in g?.SubChunks ?? [])
        {
            try
            {
                p.SubChunks.Add(new RfcRawChunk(c.Type, Convert.FromBase64String(c.Data)));
            }
            catch (FormatException)
            {
                problem = $"повреждены данные подблока 0x{c.Type:X8}";
                return null;
            }
        }
        return p;
    }

    /// <summary>
    /// Position, rotation and scale of a stored placement matrix — the same function at import and at export, so an
    /// untouched object is recognised exactly. Numbers that are not finite become rotation 0 and scale 1: one brick of
    /// exanima08 (record 4463) has NaN in all nine rotation numbers in the game's own file.
    /// </summary>
    public static (Vector3 Position, Vector3 Rotation, Vector3 Scale) PoseOf(float[] matrix)
    {
        var position = new Vector3(matrix[9], matrix[10], matrix[11]);
        if (!matrix.Take(9).All(float.IsFinite))
            return (Finite(position, 0), Vector3.Zero, Vector3.One); // no usable rotation
        var (pos, rot, scale) = SceneTransform.Decompose(new RfcPlacement { Matrix = matrix }.LocalMatrix);
        return (Finite(pos, 0), Finite(rot, 0), Finite(scale, 1));

        static Vector3 Finite(Vector3 v, float fallback) =>
            new(float.IsFinite(v.X) ? v.X : fallback, float.IsFinite(v.Y) ? v.Y : fallback, float.IsFinite(v.Z) ? v.Z : fallback);
    }

    /// <summary>
    /// The matrix to write: the stored one while the object is untouched (bit for bit, even a broken one), its rotation
    /// part with the new position when only the position changed (keeps the game's exact tilt), else composed from
    /// position/rotation/scale.
    /// </summary>
    public static float[] MatrixOf(SceneObject o)
    {
        var stored = o.Game?.Matrix;
        if (stored is { Length: 12 })
        {
            var (pos, rot, scale) = PoseOf(stored);
            if (rot == o.RotationV && scale == o.ScaleV)
            {
                if (pos == o.PositionV)
                    return (float[])stored.Clone();
                var moved = (float[])stored.Clone();
                moved[9] = o.Position[0];
                moved[10] = o.Position[1];
                moved[11] = o.Position[2];
                return moved;
            }
        }
        var c = new RfcPlacement { LocalMatrix = SceneTransform.Compose(o.PositionV, o.RotationV, o.ScaleV) };
        return c.Matrix;
    }

    private static RfcPlacementsChunk? PlacementsOf(RfcFile level, AssetPath? source)
    {
        if (level.Chunks.Any(c => c is RfcRawTopChunk raw && raw.Type == RfcChunkTypes.Placements))
            throw new InvalidDataException($"{source}: блок расстановки объектов имеет неизвестное устройство — уровень не редактируется");
        if (!IsLevel(level))
            throw new InvalidDataException($"{source}: это не уровень (нет блоков сетки и расстановки)");
        return level.Chunks.OfType<RfcPlacementsChunk>().FirstOrDefault();
    }

    /// <summary>Level files of the game: entries of Resource.rpk with a placements chunk or a grid.</summary>
    public static IEnumerable<AssetPath> FindLevels(GameData game, string package = "Resource.rpk")
    {
        var archive = game.Package(package);
        foreach (var e in archive.Entries)
        {
            if (!e.Name.EndsWith(".rfc", StringComparison.OrdinalIgnoreCase) || !RfcReader.LooksLikeRfc(archive.ReadHead(e, 4)))
                continue;
            bool level;
            try
            {
                level = RfcReader.ScanTopChunks(archive.Read(e)).Any(t => t is RfcChunkTypes.Placements or RfcChunkTypes.LevelGrid);
            }
            catch (EckFormatException)
            {
                continue;
            }
            if (level)
                yield return new AssetPath(archive.DisplayName, e.Name);
        }
    }
}
