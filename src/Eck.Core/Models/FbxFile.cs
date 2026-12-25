using System.IO.Compression;
using System.Numerics;
using System.Text;

namespace Eck.Core.Models;

/// <summary>
/// Binary FBX (versions 7.1–7.7, as Blender, Maya, 3ds Max and the Mixamo site save it; 0.9.48): the meshes where their
/// objects stand, texture coordinates, normals, materials with their pictures (inside the file or beside it). Skeletons
/// and motions are left out. The old text FBX is refused with an advice.
/// </summary>
public static class FbxFile
{
    private static readonly byte[] Signature = Encoding.ASCII.GetBytes("Kaydara FBX Binary  \0");

    public static SourceModel Read(string path)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path))!;
        return Read(File.ReadAllBytes(path), name => ObjFile.Find(dir, name) is { } file ? File.ReadAllBytes(file) : null);
    }

    public static SourceModel Read(byte[] data, Func<string, byte[]?> open) => new Builder(Tree(data, "модель"), open).Build();

    /// <summary>The records of the file; an <see cref="InvalidDataException"/> in the user's words when it is not a binary FBX (<paramref name="what"/> — what he should save again).</summary>
    internal static List<FbxNode> Tree(byte[] data, string what)
    {
        if (data.Length < 27 || !data.AsSpan(0, Signature.Length).SequenceEqual(Signature))
        {
            var head = Encoding.Latin1.GetString(data, 0, Math.Min(data.Length, 200));
            throw new InvalidDataException(head.Contains("FBX", StringComparison.Ordinal)
                ? $"Это текстовый FBX — сохраните {what} как двоичный FBX или, лучше, glTF (.glb)"
                : "Это не файл FBX");
        }
        uint version = BitConverter.ToUInt32(data, 23);
        if (version < 7000)
            throw new InvalidDataException($"FBX версии {version} слишком старый — сохраните {what} заново как FBX 2013 и новее или glTF (.glb)");
        var top = new List<FbxNode>();
        int at = 27;
        while (FbxNode.Read(data, ref at, version >= 7500) is { } node)
            top.Add(node);
        return top;
    }

    // ---------------------------------------------------------------- the tree

    /// <summary>A record of the file: its name, values and the records inside.</summary>
    internal sealed class FbxNode
    {
        public string Name = "";
        public readonly List<object> Values = new();
        public readonly List<FbxNode> Children = new();

        public FbxNode? this[string name] => Children.Find(c => c.Name == name);
        public string Text(int i = 0) => i < Values.Count && Values[i] is string s ? s : "";
        public long Id => Values.Count > 0 && Values[0] is long l ? l : 0;

        /// <summary>The numbers of an array record (or of a plain one) in one type.</summary>
        public double[] Doubles => Values.Count == 0 ? [] : Values[0] switch
        {
            double[] d => d,
            float[] f => Array.ConvertAll(f, x => (double)x),
            _ => Values.OfType<double>().ToArray(),
        };

        public int[] Ints => Values.Count == 0 ? [] : Values[0] switch
        {
            int[] i => i,
            long[] l => Array.ConvertAll(l, x => (int)x),
            _ => Values.OfType<int>().ToArray(),
        };

        /// <summary>The next record; null at the end of a list (an empty record).</summary>
        public static FbxNode? Read(byte[] d, ref int at, bool wide)
        {
            int head = wide ? 25 : 13;
            if (at + head > d.Length)
                return null;
            long end = wide ? BitConverter.ToInt64(d, at) : BitConverter.ToUInt32(d, at);
            long count = wide ? BitConverter.ToInt64(d, at + 8) : BitConverter.ToUInt32(d, at + 4);
            int nameLength = d[at + head - 1];
            if (end == 0)
            {
                at += head;
                return null;
            }
            if (end > d.Length || end <= at)
                throw new InvalidDataException("Файл FBX обрывается или повреждён");
            var node = new FbxNode { Name = Encoding.ASCII.GetString(d, at + head, nameLength) };
            int p = at + head + nameLength;
            for (long i = 0; i < count; i++)
                node.Values.Add(Value(d, ref p));
            while (p < end && Read(d, ref p, wide) is { } child)
                node.Children.Add(child);
            at = (int)end;
            return node;
        }

        private static object Value(byte[] d, ref int p)
        {
            char type = (char)d[p++];
            object Take(object value, int size, ref int at)
            {
                at += size;
                return value;
            }
            switch (type)
            {
                case 'Y': return Take((int)BitConverter.ToInt16(d, p), 2, ref p);
                case 'C' or 'B': return Take(d[p] != 0 ? 1 : 0, 1, ref p);
                case 'I': return Take(BitConverter.ToInt32(d, p), 4, ref p);
                case 'F': return Take((double)BitConverter.ToSingle(d, p), 4, ref p);
                case 'D': return Take(BitConverter.ToDouble(d, p), 8, ref p);
                case 'L': return Take(BitConverter.ToInt64(d, p), 8, ref p);
                case 'S' or 'R':
                {
                    int n = BitConverter.ToInt32(d, p);
                    p += 4;
                    if (n < 0 || p + n > d.Length)
                        throw new InvalidDataException("Файл FBX обрывается или повреждён");
                    object value = type == 'S' ? Encoding.UTF8.GetString(d, p, n) : d.AsSpan(p, n).ToArray();
                    p += n;
                    return value;
                }
                case 'f' or 'd' or 'l' or 'i' or 'b' or 'c':
                {
                    int count = BitConverter.ToInt32(d, p), packed = BitConverter.ToInt32(d, p + 4), length = BitConverter.ToInt32(d, p + 8);
                    p += 12;
                    int size = type switch { 'f' or 'i' => 4, 'd' or 'l' => 8, _ => 1 };
                    if (count < 0 || length < 0 || p + length > d.Length || (long)count * size > int.MaxValue)
                        throw new InvalidDataException("Файл FBX обрывается или повреждён");
                    var raw = new byte[count * size];
                    if (packed == 0)
                        d.AsSpan(p, Math.Min(length, raw.Length)).CopyTo(raw);
                    else
                    {
                        using var z = new ZLibStream(new MemoryStream(d, p, length), CompressionMode.Decompress);
                        z.ReadExactly(raw);
                    }
                    p += length;
                    Array result = type switch
                    {
                        'f' => new float[count],
                        'd' => new double[count],
                        'l' => new long[count],
                        'i' => new int[count],
                        _ => raw,
                    };
                    if (!ReferenceEquals(result, raw))
                        Buffer.BlockCopy(raw, 0, result, 0, raw.Length);
                    return result;
                }
                default:
                    throw new InvalidDataException($"В файле FBX неизвестный вид данных «{type}»");
            }
        }
    }

    // ---------------------------------------------------------------- its objects

    /// <summary>Where an object is in its parent: by its own numbers, or by those a movement gives it at a moment.</summary>
    internal static Matrix4x4 Local(FbxNode? p, Vector3? moved = null, Vector3? turned = null, Vector3? scaled = null)
    {
        int order = (int)(Number(p, "RotationOrder") ?? 0);
        // the FBX SDK's chain, written for row vectors: the first to act is on the left
        return Matrix4x4.CreateTranslation(-Vector(p, "ScalingPivot")) * Matrix4x4.CreateScale(scaled ?? Vector(p, "Lcl Scaling", 1)) *
               Matrix4x4.CreateTranslation(Vector(p, "ScalingPivot") + Vector(p, "ScalingOffset") - Vector(p, "RotationPivot")) *
               Inverse(Euler(Vector(p, "PostRotation"), 0)) * Euler(turned ?? Vector(p, "Lcl Rotation"), order) * Euler(Vector(p, "PreRotation"), 0) *
               Matrix4x4.CreateTranslation(Vector(p, "RotationPivot") + Vector(p, "RotationOffset") + (moved ?? Vector(p, "Lcl Translation")));
    }

    private static Matrix4x4 Inverse(Matrix4x4 m) => Matrix4x4.Invert(m, out var i) ? i : Matrix4x4.Identity;

    /// <summary>Degrees round X, Y, Z in the order of the file (0 — X first).</summary>
    private static Matrix4x4 Euler(Vector3 degrees, int order)
    {
        var r = degrees * (MathF.PI / 180f);
        var (x, y, z) = (Matrix4x4.CreateRotationX(r.X), Matrix4x4.CreateRotationY(r.Y), Matrix4x4.CreateRotationZ(r.Z));
        return order switch { 1 => x * z * y, 2 => y * z * x, 3 => y * x * z, 4 => z * x * y, 5 => z * y * x, _ => x * y * z };
    }

    private static FbxNode? Property(FbxNode? properties, string name) => properties?.Children.Find(c => c.Text() == name);

    internal static double? Number(FbxNode? properties, string name)
    {
        var values = Property(properties, name)?.Values;
        return values is { Count: > 4 } ? values[4] switch { double d => d, int i => i, long l => l, _ => null } : null;
    }

    internal static Vector3 Vector(FbxNode? properties, string name, float otherwise = 0)
    {
        var values = Property(properties, name)?.Values;
        return values is { Count: >= 7 } && values[4] is double x && values[5] is double y && values[6] is double z
            ? new Vector3((float)x, (float)y, (float)z) : new Vector3(otherwise);
    }

    // ---------------------------------------------------------------- the scene

    private sealed class Builder(List<FbxNode> top, Func<string, byte[]?> open)
    {
        private readonly Dictionary<long, FbxNode> _objects = new();
        /// <summary>What hangs on an object: (child, the property it goes to; "" — the object itself).</summary>
        private readonly Dictionary<long, List<(long Child, string Property)>> _under = new();
        private readonly Dictionary<long, long> _parent = new();
        private readonly Dictionary<long, SourcePicture?> _pictures = new();
        private readonly SourceModel _model = new();
        private readonly Dictionary<long, int> _materials = new();

        public SourceModel Build()
        {
            foreach (var o in top.Find(n => n.Name == "Objects")?.Children ?? [])
                _objects[o.Id] = o;
            foreach (var c in top.Find(n => n.Name == "Connections")?.Children ?? [])
            {
                if (c.Values.Count < 3 || c.Values[1] is not long child || c.Values[2] is not long parent)
                    continue;
                (_under.TryGetValue(parent, out var list) ? list : _under[parent] = new()).Add((child, c.Text(3)));
                if (_objects.GetValueOrDefault(child)?.Name == "Model" && _objects.GetValueOrDefault(parent)?.Name == "Model")
                    _parent[child] = parent;
            }
            var settings = top.Find(n => n.Name == "GlobalSettings")?["Properties70"];
            _model.CentimetresPerUnit = (float)(Number(settings, "UnitScaleFactor") ?? 1);
            _model.Up = (int)(Number(settings, "UpAxis") ?? 1) switch { 0 => 'x', 2 => 'z', _ => 'y' };
            int skinned = 0;
            foreach (var o in _objects.Values.Where(o => o.Name == "Model").ToList())
            {
                foreach (var (child, _) in _under.GetValueOrDefault(o.Id) ?? [])
                {
                    if (_objects.GetValueOrDefault(child) is not { Name: "Geometry" } geometry || geometry["PolygonVertexIndex"] == null)
                        continue;
                    if ((_under.GetValueOrDefault(child) ?? []).Any(u => _objects.GetValueOrDefault(u.Child) is { Name: "Deformer" }))
                        skinned++;
                    Mesh(geometry, Geometric(o) * World(o.Id, 0), MaterialsOf(o.Id));
                }
            }
            if (skinned > 0)
                _model.Notes.Add("Скелет и движения не берутся: фигура стоит так, как была привязана к костям");
            return _model;
        }

        private void Mesh(FbxNode geometry, Matrix4x4 world, List<int> materials)
        {
            var points = geometry["Vertices"]?.Doubles ?? [];
            var polygon = geometry["PolygonVertexIndex"]!.Ints;
            int firstPoint = _model.Positions.Count;
            for (int i = 0; i + 2 < points.Length; i += 3)
                _model.Positions.Add(Vector3.Transform(new Vector3((float)points[i], (float)points[i + 1], (float)points[i + 2]), world));
            int count = points.Length / 3;
            var turn = world;
            turn.Translation = Vector3.Zero;
            var forNormals = Matrix4x4.Invert(turn, out var inverse) ? Matrix4x4.Transpose(inverse) : turn;
            bool mirrored = world.GetDeterminant() < 0;

            var normals = Layer(geometry["LayerElementNormal"], "Normals", "NormalsIndex", 3);
            var uvs = Layer(geometry["LayerElementUV"], "UV", "UVIndex", 2);
            var surface = geometry["LayerElementMaterial"];
            var surfaceOf = surface?["Materials"]?.Ints ?? [];
            bool byPolygon = surface?["MappingInformationType"]?.Text() == "ByPolygon";

            int face = 0, start = 0;
            var corners = new List<SourceCorner>();
            for (int i = 0; i < polygon.Length; i++)
            {
                bool last = polygon[i] < 0;
                int point = last ? ~polygon[i] : polygon[i];
                if ((uint)point >= count)
                    throw new InvalidDataException($"Грань ссылается на точку {point}, а их {count}");
                int uv = -1, normal = -1;
                if (uvs?.Invoke(i, point, face) is { } u)
                {
                    uv = _model.Uvs.Count;
                    _model.Uvs.Add(new Vector2((float)u[0], (float)u[1]));
                }
                if (normals?.Invoke(i, point, face) is { } n)
                {
                    normal = _model.Normals.Count;
                    var v = Vector3.TransformNormal(new Vector3((float)n[0], (float)n[1], (float)n[2]), forNormals);
                    _model.Normals.Add(v.LengthSquared() > 1e-20f ? Vector3.Normalize(v) : Vector3.UnitY);
                }
                corners.Add(new SourceCorner(firstPoint + point, uv, normal));
                if (!last)
                    continue;
                if (corners.Count >= 3)
                {
                    int slot = byPolygon && face < surfaceOf.Length ? surfaceOf[face] : surfaceOf.Length > 0 ? surfaceOf[0] : 0;
                    int material = slot >= 0 && slot < materials.Count ? materials[slot] : materials.Count > 0 ? materials[0] : Plain();
                    if (mirrored)
                        corners.Reverse();
                    _model.AddPolygon(corners, material);
                }
                corners.Clear();
                start = i + 1;
                face++;
            }
            if (start < polygon.Length)
                _model.Notes.Add("Последняя грань сетки не закончена — пропущена");
        }

        /// <summary>A layer of a mesh: its value for a corner by the corner's number, its point and its polygon; null — no such layer.</summary>
        private static Func<int, int, int, double[]?>? Layer(FbxNode? layer, string values, string indices, int size)
        {
            var data = layer?[values]?.Doubles;
            if (layer == null || data == null || data.Length < size)
                return null;
            var mapping = layer["MappingInformationType"]?.Text() ?? "";
            var index = layer["ReferenceInformationType"]?.Text() is "IndexToDirect" or "Index" ? layer[indices]?.Ints : null;
            return (corner, point, face) =>
            {
                int k = mapping switch
                {
                    "ByPolygonVertex" => corner,
                    "ByVertice" or "ByVertex" => point,
                    "ByPolygon" => face,
                    _ => 0,
                };
                if (index != null)
                {
                    if ((uint)k >= index.Length)
                        return null;
                    k = index[k];
                }
                return k >= 0 && (k + 1) * size <= data.Length ? data[(k * size)..((k + 1) * size)] : null;
            };
        }

        private int Plain()
        {
            int i = _model.Materials.FindIndex(m => m.Name.Length == 0);
            if (i >= 0)
                return i;
            _model.Materials.Add(new SourceMaterial { Name = "" });
            return _model.Materials.Count - 1;
        }

        private List<int> MaterialsOf(long model)
        {
            var list = new List<int>();
            foreach (var (child, _) in _under.GetValueOrDefault(model) ?? [])
            {
                if (_objects.GetValueOrDefault(child) is not { Name: "Material" } m)
                    continue;
                if (!_materials.TryGetValue(child, out int i))
                {
                    _model.Materials.Add(Describe(child, m));
                    _materials[child] = i = _model.Materials.Count - 1;
                }
                list.Add(i);
            }
            return list;
        }

        private SourceMaterial Describe(long id, FbxNode m)
        {
            var p = m["Properties70"];
            SourcePicture? picture = null, normal = null;
            bool cutout = false;
            foreach (var (child, property) in _under.GetValueOrDefault(id) ?? [])
            {
                if (_objects.GetValueOrDefault(child) is not { Name: "Texture" } texture)
                    continue;
                var key = property.ToLowerInvariant();
                if (key.Contains("normal") || key.Contains("bump"))
                    normal ??= Picture(child, texture);
                else if (key.Contains("transparen") || key.Contains("opacity"))
                    cutout = true;
                else if (key.Contains("diffuse") || key.Contains("basecolor") || key.Contains("base_color"))
                    picture ??= Picture(child, texture);
            }
            var colour = Colour(p, "DiffuseColor") ?? Colour(p, "Diffuse") ?? new Vector3(0.8f);
            float factor = (float)(Number(p, "DiffuseFactor") ?? 1);
            if (picture != null && colour * factor == Vector3.Zero)
                colour = Vector3.One;
            double shine = Number(p, "Shininess") ?? Number(p, "ShininessExponent") ?? -1;
            float opacity = (float)(Number(p, "Opacity") ?? 1);
            var stored = Vector3.Clamp(colour * factor, Vector3.Zero, Vector3.One);
            return new SourceMaterial
            {
                Name = NameOf(m), Picture = picture, Normal = normal, Cutout = cutout,
                Colour = new Vector4(Srgb.FromLinear(stored.X), Srgb.FromLinear(stored.Y), Srgb.FromLinear(stored.Z), opacity),
                Roughness = shine >= 0 ? Math.Clamp(MathF.Sqrt(2f / ((float)shine + 2f)), 0.05f, 1f) : 0.8f,
            };
        }

        private SourcePicture? Picture(long id, FbxNode texture)
        {
            if (_pictures.TryGetValue(id, out var ready))
                return ready;
            var name = texture["RelativeFilename"]?.Text() is { Length: > 0 } relative ? relative : texture["FileName"]?.Text() ?? "";
            byte[]? data = null;
            foreach (var (child, _) in _under.GetValueOrDefault(id) ?? [])
            {
                if (_objects.GetValueOrDefault(child) is { Name: "Video" } video)
                {
                    data ??= video["Content"]?.Values.OfType<byte[]>().FirstOrDefault(b => b.Length > 0);
                    if (name.Length == 0)
                        name = video["RelativeFilename"]?.Text() ?? "";
                }
            }
            data ??= name.Length > 0 ? open(name) : null;
            var file = Path.GetFileName(name.Replace('\\', '/'));
            if (data == null && name.Length > 0)
                _model.Notes.Add($"Картинки «{file}» нет ни в файле, ни рядом с ним");
            return _pictures[id] = data == null ? null : new SourcePicture(file.Length > 0 ? file : "картинка.png", data);
        }

        // ---------------------------------------------------------------- where objects stand

        private Matrix4x4 World(long id, int depth)
        {
            if (depth > 200 || _objects.GetValueOrDefault(id) is not { } o)
                return Matrix4x4.Identity;
            var local = Local(o["Properties70"]);
            return _parent.TryGetValue(id, out long parent) ? local * World(parent, depth + 1) : local;
        }

        /// <summary>The mesh's own shift inside its object (3ds Max's pivot); children do not inherit it.</summary>
        private static Matrix4x4 Geometric(FbxNode model)
        {
            var p = model["Properties70"];
            return Matrix4x4.CreateScale(Vector(p, "GeometricScaling", 1)) * Euler(Vector(p, "GeometricRotation"), 0) *
                   Matrix4x4.CreateTranslation(Vector(p, "GeometricTranslation"));
        }


        private static Vector3? Colour(FbxNode? properties, string name)
        {
            var values = Property(properties, name)?.Values;
            return values is { Count: >= 7 } && values[4] is double x && values[5] is double y && values[6] is double z
                ? new Vector3((float)x, (float)y, (float)z) : null;
        }

        /// <summary>«name\0\1Class» → name.</summary>
        private static string NameOf(FbxNode o)
        {
            var s = o.Text(1);
            int end = s.IndexOf('\0');
            return end >= 0 ? s[..end] : s;
        }
    }
}
