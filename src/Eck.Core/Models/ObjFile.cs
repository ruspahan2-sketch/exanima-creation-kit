using System.Globalization;
using System.Numerics;

namespace Eck.Core.Models;

/// <summary>
/// Wavefront OBJ with its MTL (spec §5.2, 0.9.48): polygons, texture coordinates, normals, materials with colours and
/// pictures. Curves, lines and points are left out; the smoothing groups count only when the file has no normals.
/// </summary>
public static class ObjFile
{
    public static SourceModel Read(string path)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path))!;
        return Read(File.ReadLines(path), name =>
        {
            var file = Find(dir, name);
            return file == null ? null : File.ReadAllBytes(file);
        });
    }

    /// <summary><paramref name="open"/> gives the bytes of a file the OBJ or its MTL names (null — there is none).</summary>
    public static SourceModel Read(IEnumerable<string> lines, Func<string, byte[]?> open)
    {
        var model = new SourceModel();
        var known = new Dictionary<string, SourceMaterial>(StringComparer.OrdinalIgnoreCase);
        var used = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        int material = -1, skipped = 0;
        int Use(string name)
        {
            if (used.TryGetValue(name, out int i))
                return i;
            model.Materials.Add(known.GetValueOrDefault(name) ?? new SourceMaterial { Name = name });
            return used[name] = model.Materials.Count - 1;
        }
        foreach (var line in Joined(lines))
        {
            var words = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0 || words[0].StartsWith('#'))
                continue;
            switch (words[0])
            {
                case "v":
                    model.Positions.Add(new Vector3(F(words, 1), F(words, 2), F(words, 3)));
                    break;
                case "vt":
                    model.Uvs.Add(new Vector2(F(words, 1), words.Length > 2 ? F(words, 2) : 0));
                    break;
                case "vn":
                    model.Normals.Add(new Vector3(F(words, 1), F(words, 2), F(words, 3)));
                    break;
                case "f":
                {
                    if (material < 0)
                        material = Use("");
                    var corners = words.Skip(1).Select(w => Corner(w, model)).ToList();
                    if (corners.Count >= 3)
                        model.AddPolygon(corners, material);
                    break;
                }
                case "usemtl":
                    material = Use(Rest(line, words[0]));
                    break;
                case "mtllib":
                {
                    var name = Rest(line, words[0]);
                    if (open(name) is not { } data)
                    {
                        model.Notes.Add($"Файла материалов «{name}» рядом нет: цвета и картинки придётся выбрать самому");
                        break;
                    }
                    foreach (var m in Materials(Text(data), open, model.Notes))
                        known[m.Name] = m;
                    break;
                }
                case "l" or "p" or "curv" or "curv2" or "surf":
                    skipped++;
                    break;
            }
        }
        if (skipped > 0)
            model.Notes.Add($"Линии, точки и кривые пропущены: {skipped}");
        return model;
    }

    private static SourceCorner Corner(string word, SourceModel model)
    {
        var parts = word.Split('/');
        int Index(int k, int count, string what)
        {
            if (parts.Length <= k || parts[k].Length == 0)
                return -1;
            int n = int.Parse(parts[k], CultureInfo.InvariantCulture);
            int i = n < 0 ? count + n : n - 1;
            if (i < 0 || i >= count)
                throw new InvalidDataException($"Грань ссылается на {what} {n}, а их в файле {count}");
            return i;
        }
        int p = Index(0, model.Positions.Count, "точку");
        if (p < 0)
            throw new InvalidDataException($"Грань без точки: «{word}»");
        return new SourceCorner(p, Index(1, model.Uvs.Count, "координату текстуры"), Index(2, model.Normals.Count, "нормаль"));
    }

    private static List<SourceMaterial> Materials(string text, Func<string, byte[]?> open, List<string> notes)
    {
        var list = new List<SourceMaterial>();
        string? name = null;
        var colour = new Vector4(0.8f, 0.8f, 0.8f, 1);
        SourcePicture? picture = null, normal = null;
        float shine = -1, rough = -1, metal = 0;
        bool cutout = false;
        void Finish()
        {
            if (name == null)
                return;
            // Ns 0…1000: the exponent of the old highlight → roughness by the usual approximation
            float roughness = rough >= 0 ? rough : shine >= 0 ? Math.Clamp(MathF.Sqrt(2f / (shine + 2f)), 0.05f, 1f) : 0.8f;
            list.Add(new SourceMaterial
            {
                Name = name, Colour = picture != null && colour is { X: 0, Y: 0, Z: 0 } ? new Vector4(1, 1, 1, colour.W) : colour,
                Picture = picture, Normal = normal, Roughness = roughness, Metal = metal, Cutout = cutout,
            });
        }
        SourcePicture? Picture(string line, string key)
        {
            var file = FileOf(Rest(line, key));
            if (file.Length == 0)
                return null;
            if (open(file) is { } data)
                return new SourcePicture(Path.GetFileName(file.Replace('\\', '/')), data);
            notes.Add($"Картинки «{Path.GetFileName(file.Replace('\\', '/'))}» рядом с моделью нет");
            return null;
        }
        foreach (var raw in Joined(text.Split('\n')))
        {
            var words = raw.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0)
                continue;
            switch (words[0].ToLowerInvariant())
            {
                case "newmtl":
                    Finish();
                    name = Rest(raw, words[0]);
                    (colour, picture, normal, shine, rough, metal, cutout) = (new Vector4(0.8f, 0.8f, 0.8f, 1), null, null, -1, -1, 0, false);
                    break;
                case "kd":
                    colour = new Vector4(F(words, 1), words.Length > 3 ? F(words, 2) : F(words, 1), words.Length > 3 ? F(words, 3) : F(words, 1), colour.W);
                    break;
                case "d":
                    colour.W = F(words, words.Length > 2 ? 2 : 1);
                    break;
                case "tr":
                    colour.W = 1 - F(words, 1);
                    break;
                case "ns":
                    shine = F(words, 1);
                    break;
                case "pr":
                    rough = F(words, 1);
                    break;
                case "pm":
                    metal = F(words, 1);
                    break;
                case "map_kd":
                    picture = Picture(raw, words[0]);
                    break;
                case "map_d":
                    cutout = true;
                    break;
                case "norm" or "map_bump" or "bump" or "map_kn":
                    normal ??= Picture(raw, words[0]);
                    break;
            }
        }
        Finish();
        return list;
    }

    /// <summary>The file name of a map line: its options (-s 1 1 1, -bm 0.5, -clamp on…) come first.</summary>
    private static string FileOf(string rest)
    {
        var words = rest.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).ToList();
        while (words.Count > 1 && words[0].StartsWith('-') && words[0].Length > 1 && !char.IsDigit(words[0][1]))
        {
            var option = words[0].ToLowerInvariant();
            words.RemoveAt(0);
            int most = option is "-o" or "-s" or "-t" ? 3 : option is "-mm" ? 2 : 1;
            for (int k = 0; k < most && words.Count > 1 && (k == 0 || float.TryParse(words[0], NumberStyles.Float, CultureInfo.InvariantCulture, out _)); k++)
                words.RemoveAt(0);
        }
        return string.Join(' ', words);
    }

    /// <summary>A file named in the model: as written, else by its name alone beside the model (paths of another computer).</summary>
    internal static string? Find(string dir, string name)
    {
        var clean = name.Trim().Trim('"').Replace('\\', '/');
        foreach (var candidate in new[] { clean, Path.GetFileName(clean), "textures/" + Path.GetFileName(clean), Path.GetFileNameWithoutExtension(clean) + ".png" })
        {
            try
            {
                var full = Path.GetFullPath(Path.Combine(dir, candidate));
                if (candidate.Length > 0 && File.Exists(full))
                    return full;
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException)
            {
                // not a path of this computer: the next guess
            }
        }
        return null;
    }

    private static string Text(byte[] data)
    {
        // names of materials may be in the computer's own letters: UTF-8 when it reads as such, else Latin-1
        try
        {
            return new System.Text.UTF8Encoding(false, true).GetString(data);
        }
        catch (System.Text.DecoderFallbackException)
        {
            return System.Text.Encoding.Latin1.GetString(data);
        }
    }

    /// <summary>Lines with a trailing «\» go on in the next one.</summary>
    private static IEnumerable<string> Joined(IEnumerable<string> lines)
    {
        string? begun = null;
        foreach (var raw in lines)
        {
            var line = raw.TrimEnd('\r', ' ', '\t');
            if (line.EndsWith('\\'))
            {
                begun += line[..^1] + " ";
                continue;
            }
            yield return begun + line;
            begun = null;
        }
        if (begun != null)
            yield return begun;
    }

    private static string Rest(string line, string key)
    {
        var t = line.TrimStart();
        return t.Length > key.Length ? t[key.Length..].Trim() : "";
    }

    private static float F(string[] words, int i) =>
        i < words.Length ? float.Parse(words[i], NumberStyles.Float, CultureInfo.InvariantCulture)
            : throw new InvalidDataException($"Строка «{string.Join(' ', words)}» короче, чем должна быть");
}
