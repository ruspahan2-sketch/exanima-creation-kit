using System.Numerics;
using System.Runtime.CompilerServices;
using Eck.Core.Assets;
using Eck.Core.Characters;
using Eck.Core.Diagnostics;
using Eck.Core.Formats.Rfc;
using Eck.Editor.Render;

namespace Eck.Editor.Scene;

/// <summary>A body posed on the CPU: its mesh in the pose and the posed bones (model space) clothes go onto.</summary>
public sealed record PosedBody(CpuModel Model, IReadOnlyDictionary<int, Matrix4x4> Bones);

/// <summary>
/// Poses the game's bodies for the view. A race's body is <c>&lt;key&gt;base.rfc</c> (its parts are the bones 01…18);
/// humans and ancients draw the skin <c>&lt;key&gt;morph.rfc</c> over it, other races draw their parts; both bend with
/// the weights the game works out from the parts (<see cref="BodyWeights"/>, 0.9.46). The standing stance is the game's
/// own (humanoid.rsq, set of the race, slot Idle, key 0); a lying body takes its bones from the level record.
/// </summary>
public static class Bodies
{
    private static readonly ConditionalWeakTable<GameData, Dictionary<string, object>> Cache = new();

    /// <summary>The body file's bones (cached per game).</summary>
    public static BodySkeleton Skeleton(GameData game, AssetPath body) => Cached(game, "skel|" + body, () => BodySkeleton.From(game.ReadModel(body)));

    /// <summary>
    /// The standing stance of a race's motion set (Default for humans) with things in the hands held the way of
    /// <paramref name="style"/> (<see cref="HeldItem.StyleOf"/>), null — no motions.
    /// </summary>
    public static MotionKey? Idle(GameData game, string set = HumanoidMotions.BaseSet, uint style = 0) =>
        HumanoidMotions.Load(game) is { } m ? m.Idle(set, style) ?? m.Idle() : null;

    /// <summary>Which motion set a race uses: the record's 16-byte set name at +0x48 (FUN_1001523f0) — "Default" for most.</summary>
    public static string MotionSet(RaceInfo? race) => race?.MotionSet is { Length: > 0 } s ? s : HumanoidMotions.BaseSet;

    /// <summary>
    /// The model posed: each vertex moves with its bones (skin: <paramref name="binding"/>; plain parts: the part's
    /// bone). <paramref name="pose"/> — bone → posed world matrix in the same space as the rest (model or world).
    /// </summary>
    public static PosedBody Pose(CpuModel model, string key, BodySkeleton skeleton, IReadOnlyDictionary<int, Matrix4x4> pose, SkinBinding? binding)
    {
        var skin = SkinBinding.SkinMatrices(skeleton.Rest, pose);
        var src = model.Vertices;
        var dst = new float[src.Length];
        int count = src.Length / CpuModel.Stride;
        // which part each vertex belongs to (its part's transform takes it to model space)
        var partOf = new int[count];
        Array.Fill(partOf, -1);
        for (int p = 0; p < model.Parts.Count; p++)
            foreach (var s in model.Parts[p].Surfaces)
                for (int i = s.FirstIndex; i < s.FirstIndex + s.IndexCount; i++)
                    partOf[model.Indices[i]] = p;
        // a part moves with its own bone, or with the nearest bone above it (eyes, jaws, helpers of other races' bodies)
        var boneOfPart = model.Parts.Select(p => BodySkeleton.Number(p.Name) is > 0 and var n ? n
            : p.Node >= 0 && p.Node < skeleton.NodeBone.Length ? skeleton.NodeBone[p.Node] : 0).ToArray();
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        for (int v = 0; v < count; v++)
        {
            int o = v * CpuModel.Stride;
            var part = partOf[v] >= 0 ? model.Parts[partOf[v]].Transform : Matrix4x4.Identity;
            var position = Vector3.Transform(new Vector3(src[o], src[o + 1], src[o + 2]), part);
            var normal = Vector3.TransformNormal(new Vector3(src[o + 3], src[o + 4], src[o + 5]), part);
            Matrix4x4 m;
            if (binding != null && v < binding.Count)
                m = binding.MatrixOf(v, skin);
            else if (partOf[v] >= 0 && skin.TryGetValue(boneOfPart[partOf[v]], out var bone))
                m = bone;
            else
                m = Matrix4x4.Identity;
            position = Vector3.Transform(position, m);
            normal = Vector3.Normalize(Vector3.TransformNormal(normal, m));
            if (float.IsNaN(normal.X))
                normal = Vector3.UnitY;
            dst[o] = position.X;
            dst[o + 1] = position.Y;
            dst[o + 2] = position.Z;
            dst[o + 3] = normal.X;
            dst[o + 4] = normal.Y;
            dst[o + 5] = normal.Z;
            dst[o + 6] = src[o + 6];
            dst[o + 7] = src[o + 7];
            if (partOf[v] >= 0)
            {
                min = Vector3.Min(min, position);
                max = Vector3.Max(max, position);
            }
        }
        if (min.X > max.X)
            min = max = Vector3.Zero;
        var parts = new List<CpuPart>();
        var triangles = new List<Vector3>();
        var trianglePart = new List<int>();
        for (int p = 0; p < model.Parts.Count; p++)
        {
            var old = model.Parts[p];
            var pMin = new Vector3(float.MaxValue);
            var pMax = new Vector3(float.MinValue);
            foreach (var s in old.Surfaces)
            {
                for (int i = s.FirstIndex; i < s.FirstIndex + s.IndexCount; i++)
                {
                    int o = (int)model.Indices[i] * CpuModel.Stride;
                    var q = new Vector3(dst[o], dst[o + 1], dst[o + 2]);
                    pMin = Vector3.Min(pMin, q);
                    pMax = Vector3.Max(pMax, q);
                    if (!s.Material.Hidden)
                    {
                        triangles.Add(q);
                        if ((i - s.FirstIndex) % 3 == 2)
                            trianglePart.Add(p);
                    }
                }
            }
            if (pMin.X > pMax.X)
                pMin = pMax = Vector3.Zero;
            parts.Add(new CpuPart
            {
                Name = old.Name, Node = old.Node, ParentNode = old.ParentNode, RootNode = old.RootNode,
                Transform = Matrix4x4.Identity, Surfaces = old.Surfaces, BoundsMin = pMin, BoundsMax = pMax,
            });
        }
        var posed = new CpuModel
        {
            Key = model.Key + "|pose:" + key, Path = model.Path, Data = null, ObjectSpace = model.ObjectSpace,
            Vertices = dst, Indices = model.Indices, Parts = parts, Materials = model.Materials,
            BoundsMin = min, BoundsMax = max, Triangles = triangles.ToArray(), TrianglePart = trianglePart.ToArray(),
            Markers = new Dictionary<string, Vector3>(),
        };
        return new PosedBody(posed, pose);
    }

    /// <summary>
    /// The model in a race's standing stance (cached per game, model and motion set: every creature of the race shares
    /// one posed model, so the view draws them as instances). Null — the game has no motions: the file's own pose.
    /// </summary>
    public static PosedBody? Standing(GameData game, CpuModel model, BodySkeleton skeleton, string set, uint style, SkinBinding? binding)
    {
        if (Idle(game, set, style) is not { } key)
            return null;
        return Cached(game, $"stand|{model.Key}|{set}|{style:X}", () => Pose(model, $"idle:{set}:{style:X}", skeleton, skeleton.Pose(key), binding));
    }

    private sealed record MorphsOf(BodyMorphs? Value);

    /// <summary>The body morphs of a race's skin file (cached per game), null — it has none.</summary>
    public static BodyMorphs? Morphs(GameData game, AssetPath skin) =>
        Cached(game, "morphs|" + skin, () => new MorphsOf(BodyMorphs.From(game.ReadModel(skin)))).Value;

    /// <summary>
    /// The skin of a character's own build (0.9.45): every point moved by the morphs of <paramref name="weights"/>, the
    /// normals turned as the surface under them turned. The file's own body — the model itself.
    /// </summary>
    public static CpuModel Shaped(GameData game, CpuModel skin, BodyMorphs morphs, IReadOnlyList<float> weights, string key)
    {
        var points = Cached(game, "points|" + skin.Key, () => PointOfVertex(skin, morphs));
        var moved = morphs.Morph(weights);
        var before = Normals(skin, points, morphs.Points);
        var after = Normals(skin, points, moved);
        var v = (float[])skin.Vertices.Clone();
        for (int i = 0; i < points.Length; i++)
        {
            if (points[i] < 0)
                continue;
            int o = i * CpuModel.Stride;
            var p = moved[points[i]];
            var n = new Vector3(v[o + 3], v[o + 4], v[o + 5]) + after[points[i]] - before[points[i]];
            float l = n.Length();
            v[o] = p.X;
            v[o + 1] = p.Y;
            v[o + 2] = p.Z;
            if (l > 1e-4f)
            {
                v[o + 3] = n.X / l;
                v[o + 4] = n.Y / l;
                v[o + 5] = n.Z / l;
            }
        }
        return new CpuModel
        {
            Key = skin.Key + "|build:" + key, Path = skin.Path, Data = null, ObjectSpace = skin.ObjectSpace, Vertices = v, Indices = skin.Indices,
            Parts = skin.Parts, Materials = skin.Materials, BoundsMin = skin.BoundsMin, BoundsMax = skin.BoundsMax, Triangles = skin.Triangles,
            TrianglePart = skin.TrianglePart, Markers = skin.Markers,
        };
    }

    /// <summary>Which point of the morph block each drawn vertex is (the mesh repeats points along the seams of its UV layout), −1 — none.</summary>
    private static int[] PointOfVertex(CpuModel skin, BodyMorphs morphs)
    {
        static (int, int, int) Cell(Vector3 p) => ((int)MathF.Round(p.X * 500), (int)MathF.Round(p.Y * 500), (int)MathF.Round(p.Z * 500));
        var at = new Dictionary<(int, int, int), int>();
        for (int i = 0; i < morphs.Points.Length; i++)
            at.TryAdd(Cell(morphs.Points[i]), i);
        var result = new int[skin.Vertices.Length / CpuModel.Stride];
        for (int v = 0; v < result.Length; v++)
        {
            int o = v * CpuModel.Stride;
            result[v] = at.GetValueOrDefault(Cell(new Vector3(skin.Vertices[o], skin.Vertices[o + 1], skin.Vertices[o + 2])), -1);
        }
        return result;
    }

    /// <summary>Smooth normals of the points (each triangle counts by its area).</summary>
    private static Vector3[] Normals(CpuModel skin, int[] pointOf, Vector3[] points)
    {
        var n = new Vector3[points.Length];
        for (int t = 0; t + 2 < skin.Indices.Length; t += 3)
        {
            int a = pointOf[skin.Indices[t]], b = pointOf[skin.Indices[t + 1]], c = pointOf[skin.Indices[t + 2]];
            if (a < 0 || b < 0 || c < 0)
                continue;
            var f = Vector3.Cross(points[b] - points[a], points[c] - points[a]);
            n[a] += f;
            n[b] += f;
            n[c] += f;
        }
        for (int i = 0; i < n.Length; i++)
            n[i] = n[i].LengthSquared() > 1e-12f ? Vector3.Normalize(n[i]) : Vector3.Zero;
        return n;
    }

    /// <summary>A body of its own build in the race's standing stance (not shared, not kept).</summary>
    public static PosedBody StandingOwn(GameData game, CpuModel model, BodySkeleton skeleton, string set, uint style, SkinBinding? binding) =>
        Idle(game, set, style) is { } key ? Pose(model, $"idle:{set}:{style:X}", skeleton, skeleton.Pose(key), binding) : new PosedBody(model, skeleton.Rest);

    /// <summary>A race's body as the game bends it: bones and weights of its parts' points (cached per game).</summary>
    public static BodyWeights Weights(GameData game, AssetPath body) =>
        Cached(game, "weights|" + body, () => BodyWeights.From(game.ReadModel(body), Skeleton(game, body)));

    /// <summary>How each vertex of a drawn body bends and the body part of each triangle.</summary>
    public sealed record BoundBody(SkinBinding Binding, int[] TriangleParts);

    /// <summary>
    /// The binding of what is drawn for a body — its skin, or its parts themselves — to its bones (cached per game, model
    /// and body). Pieces that are no body part (eyes, jaws of other races) go stiffly with the bone above them.
    /// </summary>
    public static BoundBody Binding(GameData game, CpuModel drawn, BodySkeleton skeleton, AssetPath body)
    {
        return Cached(game, "bind|" + drawn.Key + "|" + body, () =>
        {
            bool skin = drawn.Path != body;
            var (points, partOf) = RestPoints(drawn);
            int Bone(int part) => part < 0 ? 0 : BodySkeleton.Number(drawn.Parts[part].Name);
            var weights = Weights(game, body);
            var binding = weights.Bind(points, out _, skin ? null : v => Bone(partOf[v]));
            var triangles = skin ? weights.PartsOf(points, drawn.Indices) : new int[drawn.Indices.Length / 3];
            if (!skin)
            {
                const int n = SkinBinding.PerVertex;
                int Above(int part) => Bone(part) is > 0 and var own ? own
                    : part >= 0 && drawn.Parts[part].Node is >= 0 and var node && node < skeleton.NodeBone.Length ? skeleton.NodeBone[node] : 0;
                for (int v = 0; v < points.Length; v++)
                {
                    if (partOf[v] < 0 || Bone(partOf[v]) > 0)
                        continue;
                    Array.Clear(binding.Bones, v * n, n);
                    Array.Clear(binding.Weights, v * n, n);
                    binding.Bones[v * n] = Above(partOf[v]);
                    binding.Weights[v * n] = 1;
                }
                for (int t = 0; t < triangles.Length; t++)
                    triangles[t] = Above(partOf[drawn.Indices[3 * t]]);
            }
            return new BoundBody(binding, triangles);
        });
    }

    /// <summary>The vertices of a model where its file has them (model space) and the part each belongs to (−1 — none).</summary>
    private static (Vector3[] Points, int[] PartOf) RestPoints(CpuModel model)
    {
        var points = new Vector3[model.Vertices.Length / CpuModel.Stride];
        var partOf = new int[points.Length];
        Array.Fill(partOf, -1);
        for (int p = 0; p < model.Parts.Count; p++)
            foreach (var s in model.Parts[p].Surfaces)
                for (int i = s.FirstIndex; i < s.FirstIndex + s.IndexCount; i++)
                    partOf[model.Indices[i]] = p;
        for (int v = 0; v < points.Length; v++)
        {
            int o = v * CpuModel.Stride;
            var local = new Vector3(model.Vertices[o], model.Vertices[o + 1], model.Vertices[o + 2]);
            points[v] = partOf[v] >= 0 ? Vector3.Transform(local, model.Parts[partOf[v]].Transform) : local;
        }
        return (points, partOf);
    }

    /// <summary>
    /// A posed body without the parts its clothes cover wholly (<see cref="DressedBody.HiddenParts"/>): they would come
    /// through the cloth, and the game does not draw them either.
    /// </summary>
    public static CpuModel Without(CpuModel posed, int[] triangleParts, IReadOnlySet<int> hidden, string key)
    {
        if (hidden.Count == 0)
            return posed;
        var indices = new List<uint>(posed.Indices.Length);
        var parts = new List<CpuPart>();
        var picked = new List<Vector3>();
        var pickedPart = new List<int>();
        Vector3 At(uint v) => new(posed.Vertices[v * CpuModel.Stride], posed.Vertices[v * CpuModel.Stride + 1], posed.Vertices[v * CpuModel.Stride + 2]);
        for (int p = 0; p < posed.Parts.Count; p++)
        {
            var old = posed.Parts[p];
            var surfaces = new List<CpuSurface>();
            foreach (var s in old.Surfaces)
            {
                int first = indices.Count;
                for (int i = s.FirstIndex; i + 2 < s.FirstIndex + s.IndexCount; i += 3)
                {
                    if (hidden.Contains(triangleParts[i / 3]))
                        continue;
                    for (int k = 0; k < 3; k++)
                        indices.Add(posed.Indices[i + k]);
                    if (s.Material.Hidden)
                        continue;
                    for (int k = 0; k < 3; k++)
                        picked.Add(At(posed.Indices[i + k]));
                    pickedPart.Add(p);
                }
                if (indices.Count > first)
                    surfaces.Add(new CpuSurface { Material = s.Material, FirstIndex = first, IndexCount = indices.Count - first });
            }
            parts.Add(new CpuPart
            {
                Name = old.Name, Node = old.Node, ParentNode = old.ParentNode, RootNode = old.RootNode, Transform = old.Transform, Surfaces = surfaces,
                BoundsMin = old.BoundsMin, BoundsMax = old.BoundsMax,
            });
        }
        return new CpuModel
        {
            Key = posed.Key + "|without:" + key, Path = posed.Path, Data = null, ObjectSpace = posed.ObjectSpace, Vertices = posed.Vertices, Indices = indices.ToArray(),
            Parts = parts, Materials = posed.Materials, BoundsMin = posed.BoundsMin, BoundsMax = posed.BoundsMax, Triangles = picked.ToArray(),
            TrianglePart = pickedPart.ToArray(), Markers = posed.Markers,
        };
    }

    /// <summary>A garment's model file (cached per game); null — the game has none of that name.</summary>
    public static RfcFile? GarmentFile(GameData game, Apparel item) => Cached(game, "garment|" + item.Model, () =>
    {
        try
        {
            return new GarmentModel(game.FindEntry(item.ModelPath) == null ? null : game.ReadModel(item.ModelPath));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or KeyNotFoundException or Eck.Core.IO.EckFormatException)
        {
            Log.Warn("view", $"Одежда {item.Model}: {ex.Message}");
            return new GarmentModel(null);
        }
    }).File;

    private sealed record GarmentModel(RfcFile? File);

    /// <summary>
    /// Everything a body wears as one model bent with it (0.9.46): one part per thing, each surface in the garment's own
    /// painted material. <paramref name="plain"/> — the bones of the race's file, <paramref name="skeleton"/> and
    /// <paramref name="shift"/> — of this body's build. Null — nothing to see.
    /// </summary>
    public static CpuModel? Clothes(ModelLibrary library, GameData game, IReadOnlyList<(Apparel Item, RfcFile Model)> worn, DressedBody dressed, BodySkeleton plain,
        BodySkeleton skeleton, IReadOnlyDictionary<int, Matrix4x4> pose, BodyWeights weights, MorphField? shift, string key)
    {
        var meshes = WornMesh.Build(dressed, worn.Select(w => w.Model).ToList(), plain, weights);
        if (meshes.Count == 0)
            return null;
        var skin = SkinBinding.SkinMatrices(skeleton.Rest, pose);
        var vertices = new float[meshes.Sum(m => m.Points.Length) * CpuModel.Stride];
        var indices = new List<uint>();
        var parts = new List<CpuPart>();
        var materials = new Dictionary<(int, string), CpuMaterial>();
        var picked = new List<Vector3>();
        var pickedPart = new List<int>();
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        int at = 0;
        foreach (var thing in meshes.GroupBy(m => m.Item).OrderBy(g => g.Key))
        {
            var (item, file) = worn[thing.Key];
            var surfaces = new List<(CpuMaterial Material, List<uint> Indices)>();
            foreach (var m in thing)
            {
                uint first = (uint)(at / CpuModel.Stride);
                int start = at;
                Parallel.For(0, m.Points.Length, v =>
                {
                    var p = m.Points[v];
                    if (shift != null)
                        p += shift.At(p);
                    var bend = m.Binding.MatrixOf(v, skin);
                    p = Vector3.Transform(p, bend);
                    var n = Vector3.Normalize(Vector3.TransformNormal(m.Normals[v], bend));
                    if (float.IsNaN(n.X))
                        n = Vector3.UnitY;
                    int o = start + v * CpuModel.Stride;
                    (vertices[o], vertices[o + 1], vertices[o + 2]) = (p.X, p.Y, p.Z);
                    (vertices[o + 3], vertices[o + 4], vertices[o + 5]) = (n.X, n.Y, n.Z);
                    (vertices[o + 6], vertices[o + 7]) = (m.Uvs[v].X, m.Uvs[v].Y);
                });
                at += m.Points.Length * CpuModel.Stride;
                foreach (var s in m.Surfaces)
                {
                    if (!materials.TryGetValue((thing.Key, s.Material), out var material))
                        materials[(thing.Key, s.Material)] = material = library.Garment(game, item, s.Material) ?? library.MaterialOf(game, s.Material, file, item.ModelPath);
                    if (surfaces.FirstOrDefault(x => x.Material == material).Indices is not { } list)
                        surfaces.Add((material, list = new()));
                    list.AddRange(s.Indices.Select(i => first + (uint)i));
                }
            }
            var ready = new List<CpuSurface>();
            var pmin = new Vector3(float.MaxValue);
            var pmax = new Vector3(float.MinValue);
            foreach (var (material, list) in surfaces)
            {
                ready.Add(new CpuSurface { Material = material, FirstIndex = indices.Count, IndexCount = list.Count });
                indices.AddRange(list);
                foreach (uint i in list)
                {
                    int o = (int)i * CpuModel.Stride;
                    var p = new Vector3(vertices[o], vertices[o + 1], vertices[o + 2]);
                    pmin = Vector3.Min(pmin, p);
                    pmax = Vector3.Max(pmax, p);
                    if (!material.Hidden)
                        picked.Add(p);
                }
                if (!material.Hidden)
                    pickedPart.AddRange(Enumerable.Repeat(parts.Count, list.Count / 3));
            }
            parts.Add(new CpuPart { Name = item.Model, Node = -1, Transform = Matrix4x4.Identity, Surfaces = ready, BoundsMin = pmin, BoundsMax = pmax });
            min = Vector3.Min(min, pmin);
            max = Vector3.Max(max, pmax);
        }
        return new CpuModel
        {
            Key = "clothes|" + key, Path = new AssetPath(Apparel.Package, worn[0].Item.Model.ToLowerInvariant()), Data = null, ObjectSpace = false, Vertices = vertices,
            Indices = indices.ToArray(), Parts = parts, Materials = materials.Values.Distinct().ToList(), BoundsMin = min, BoundsMax = max,
            Triangles = picked.ToArray(), TrianglePart = pickedPart.ToArray(), Markers = new Dictionary<string, Vector3>(),
        };
    }

    private static T Cached<T>(GameData game, string key, Func<T> make) where T : class
    {
        var table = Cache.GetValue(game, _ => new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase));
        lock (table)
        {
            if (table.TryGetValue(key, out var found))
                return (T)found;
        }
        var made = make();
        lock (table)
        {
            table[key] = made;
        }
        return made;
    }
}
