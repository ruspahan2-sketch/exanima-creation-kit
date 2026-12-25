using System.Numerics;

namespace Eck.Core.Models;

/// <summary>A picture that came with a model file: its name and the encoded bytes (PNG, JPG, TGA…).</summary>
public sealed record SourcePicture(string Name, byte[] Data);

/// <summary>A material of a model file, as much of it as the game's materials can take.</summary>
public sealed class SourceMaterial
{
    public required string Name { get; init; }
    /// <summary>The base colour as stored in pictures (sRGB, 0…1), alpha — opacity.</summary>
    public Vector4 Colour { get; init; } = Vector4.One;
    public SourcePicture? Picture { get; init; }
    public SourcePicture? Normal { get; init; }
    /// <summary>glTF's roughness and metal in one picture (green, blue).</summary>
    public SourcePicture? Rough { get; init; }
    public float Roughness { get; init; } = 0.8f;
    public float Metal { get; init; }
    /// <summary>Holes by the picture's alpha (leaves, gratings).</summary>
    public bool Cutout { get; init; }
    public bool TwoSided { get; init; }
}

/// <summary>A triangle's corner: its position, texture coordinate and normal in the model's lists (−1 — none).</summary>
public readonly record struct SourceCorner(int Position, int Uv = -1, int Normal = -1);

public readonly record struct SourceTriangle(SourceCorner A, SourceCorner B, SourceCorner C, int Material);

/// <summary>
/// A model read from a file of another program (OBJ, glTF, FBX) or made by the kit (<see cref="Shapes"/>), before it
/// becomes a model of the game (<see cref="GameModel"/>): right-handed, front faces counter-clockwise, texture
/// coordinates counted from the bottom of the picture (as the game's and OBJ).
/// </summary>
public sealed class SourceModel
{
    public string Name { get; set; } = "";
    public List<SourceMaterial> Materials { get; } = new();
    public List<Vector3> Positions { get; } = new();
    public List<Vector2> Uvs { get; } = new();
    public List<Vector3> Normals { get; } = new();
    public List<SourceTriangle> Triangles { get; } = new();
    /// <summary>Centimetres in one unit of the file when the file says so (glTF — metres, FBX — its own scale); null — it does not (OBJ).</summary>
    public float? CentimetresPerUnit { get; set; }
    /// <summary>The file's own axis up when it says so: 'x', 'y' or 'z'; null — it does not (OBJ).</summary>
    public char? Up { get; set; }
    /// <summary>What of the file was left out or guessed, for the user.</summary>
    public List<string> Notes { get; } = new();

    public (Vector3 Min, Vector3 Max) Bounds()
    {
        if (Positions.Count == 0)
            return (Vector3.Zero, Vector3.Zero);
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var t in Triangles)
            foreach (var c in new[] { t.A, t.B, t.C })
            {
                min = Vector3.Min(min, Positions[c.Position]);
                max = Vector3.Max(max, Positions[c.Position]);
            }
        return Triangles.Count == 0 ? (Vector3.Zero, Vector3.Zero) : (min, max);
    }

    /// <summary>
    /// How many centimetres a unit of the file most likely is when the file does not say: things are rarely over 50 units
    /// tall in metres and rarely under 5 in centimetres.
    /// </summary>
    public float GuessCentimetres()
    {
        if (CentimetresPerUnit is { } said)
            return said;
        var (min, max) = Bounds();
        var size = max - min;
        return MathF.Max(size.X, MathF.Max(size.Y, size.Z)) <= 50f ? 100f : 1f;
    }

    /// <summary>
    /// The model moved by <paramref name="m"/> (row vectors); a mirroring one turns the triangles over so that their front
    /// stays in front.
    /// </summary>
    public SourceModel Transformed(Matrix4x4 m)
    {
        var copy = new SourceModel { Name = Name, CentimetresPerUnit = CentimetresPerUnit, Up = Up };
        copy.Materials.AddRange(Materials);
        copy.Uvs.AddRange(Uvs);
        copy.Notes.AddRange(Notes);
        foreach (var p in Positions)
            copy.Positions.Add(Vector3.Transform(p, m));
        var turn = m;
        turn.Translation = Vector3.Zero;
        var forNormals = Matrix4x4.Invert(turn, out var inverse) ? Matrix4x4.Transpose(inverse) : turn;
        foreach (var n in Normals)
        {
            var v = Vector3.TransformNormal(n, forNormals);
            copy.Normals.Add(v.LengthSquared() > 1e-20f ? Vector3.Normalize(v) : Vector3.UnitY);
        }
        bool mirrored = m.GetDeterminant() < 0;
        foreach (var t in Triangles)
            copy.Triangles.Add(mirrored ? t with { B = t.C, C = t.B } : t);
        return copy;
    }

    /// <summary>Adds a polygon (three or more corners, counter-clockwise from the front) as triangles.</summary>
    public void AddPolygon(IReadOnlyList<SourceCorner> corners, int material)
    {
        foreach (var (a, b, c) in Polygons.Triangulate(corners.Select(k => Positions[k.Position]).ToList()))
            Triangles.Add(new SourceTriangle(corners[a], corners[b], corners[c], material));
    }
}

/// <summary>Polygons of model files into triangles.</summary>
public static class Polygons
{
    /// <summary>
    /// Triangles of a flat polygon by the corners' numbers, keeping its winding: a triangle as it is, a quad by the
    /// diagonal that bends less, a bigger one by cutting ears (a polygon may be concave).
    /// </summary>
    public static List<(int A, int B, int C)> Triangulate(IReadOnlyList<Vector3> p)
    {
        var result = new List<(int, int, int)>(Math.Max(0, p.Count - 2));
        if (p.Count < 3)
            return result;
        if (p.Count == 3)
        {
            result.Add((0, 1, 2));
            return result;
        }
        // Newell's normal: right for concave and slightly bent polygons too
        var normal = Vector3.Zero;
        for (int i = 0; i < p.Count; i++)
        {
            var (a, b) = (p[i], p[(i + 1) % p.Count]);
            normal += new Vector3((a.Y - b.Y) * (a.Z + b.Z), (a.Z - b.Z) * (a.X + b.X), (a.X - b.X) * (a.Y + b.Y));
        }
        if (p.Count == 4)
        {
            // both ways to cut; the one whose triangles look the polygon's way, the shorter diagonal when both do
            bool first = Fits(0, 1, 2) && Fits(0, 2, 3), second = Fits(1, 2, 3) && Fits(1, 3, 0);
            if (second && (!first || Vector3.DistanceSquared(p[1], p[3]) < Vector3.DistanceSquared(p[0], p[2])))
                result.AddRange([(1, 2, 3), (1, 3, 0)]);
            else
                result.AddRange([(0, 1, 2), (0, 2, 3)]);
            return result;
        }
        var left = Enumerable.Range(0, p.Count).ToList();
        while (left.Count > 3)
        {
            int cut = -1;
            for (int i = 0; i < left.Count && cut < 0; i++)
            {
                int a = left[(i + left.Count - 1) % left.Count], b = left[i], c = left[(i + 1) % left.Count];
                if (Fits(a, b, c) && !left.Any(k => k != a && k != b && k != c && Inside(p[k], p[a], p[b], p[c])))
                    cut = i;
            }
            // nothing fits (a polygon that crosses itself): any corner, so that the rest still shows
            if (cut < 0)
                cut = 0;
            result.Add((left[(cut + left.Count - 1) % left.Count], left[cut], left[(cut + 1) % left.Count]));
            left.RemoveAt(cut);
        }
        result.Add((left[0], left[1], left[2]));
        return result;

        bool Fits(int a, int b, int c) => Vector3.Dot(Vector3.Cross(p[b] - p[a], p[c] - p[a]), normal) > 0;

        bool Inside(Vector3 x, Vector3 a, Vector3 b, Vector3 c) =>
            Vector3.Dot(Vector3.Cross(b - a, x - a), normal) >= 0 && Vector3.Dot(Vector3.Cross(c - b, x - b), normal) >= 0 &&
            Vector3.Dot(Vector3.Cross(a - c, x - c), normal) >= 0;
    }
}

/// <summary>Reads a model of another program by the file's extension.</summary>
public static class ModelFiles
{
    /// <summary>(a .blend goes through Blender itself: <see cref="Export.BlenderApp.Ready"/>)</summary>
    public static readonly string[] Extensions = [".blend", ".glb", ".gltf", ".fbx", ".obj"];

    /// <summary>The most triangles one model may have: the game builds its collision tree up to this many (FUN_1001c8690).</summary>
    public const int MaxTriangles = 99_999;

    /// <summary>
    /// Reads a model file. Throws <see cref="InvalidDataException"/> with a text for the user when it holds no triangles,
    /// is broken or of a kind the kit does not know.
    /// </summary>
    public static SourceModel Read(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        SourceModel model;
        try
        {
            model = ext switch
            {
                ".obj" => ObjFile.Read(path),
                ".glb" or ".gltf" => GltfFile.Read(path),
                ".fbx" => FbxFile.Read(path),
                _ => throw new InvalidDataException($"Модели «{ext}» комплект не читает — нужен {string.Join(", ", Extensions)}"),
            };
        }
        catch (Exception ex) when (ex is IndexOutOfRangeException or ArgumentException or FormatException or OverflowException or KeyNotFoundException or EndOfStreamException)
        {
            throw new InvalidDataException($"Файл модели повреждён или записан непривычно: {ex.Message}", ex);
        }
        model.Name = Path.GetFileNameWithoutExtension(path);
        model.Triangles.RemoveAll(t => t.A.Position == t.B.Position || t.B.Position == t.C.Position || t.A.Position == t.C.Position);
        if (model.Triangles.Count == 0)
            throw new InvalidDataException("В файле нет ни одного треугольника");
        if (model.Positions.Any(p => !float.IsFinite(p.X) || !float.IsFinite(p.Y) || !float.IsFinite(p.Z)))
            throw new InvalidDataException("В файле есть точки без настоящих координат (не число)");
        return model;
    }
}
