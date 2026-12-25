using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text;
using Eck.Core.Assets;

namespace Eck.Core.Characters;

/// <summary>One key of a motion: per bone (number 1…n at index n−1) its local rotation in the parent, and the root (pelvis) position.</summary>
public sealed record MotionKey(float Time, Vector3 Root, Quaternion[] Rotations, uint[] Flags);

/// <summary>A motion of a slot (Walk, Idle, Unconcious 1 …): keys at absolute times; flag bit 0 — it loops.</summary>
public sealed record Motion(string Slot, uint Flags, IReadOnlyList<MotionKey> Keys)
{
    public bool Loops => (Flags & 1) != 0;
}

/// <summary>A set of motions (Default, One Handed, Golem …); empty slots fall back to the parent set.</summary>
public sealed record MotionSet(string Name, string Parent, int ParentIndex, Motion?[] Slots);

/// <summary>
/// <c>Resource.rpk/humanoid.rsq</c>: the skeleton chunk 0x3D000000 (18 RFC nodes) and the motions chunk 0x3DAB:
/// u32 bones, slots, sets; slots × {name[16]; u32; u32}; sets × {name[16]; parent[16]; slots × record}; a record is
/// i32 n (&lt; 1 — empty), u32 flags, f32 time[n], f32 root[n][3], n × bones × {f32 x, y, z, w; u32 flag}.
/// A key's quaternion is the bone's <b>absolute local rotation in its parent</b> (rows as
/// <see cref="Matrix4x4.CreateFromQuaternion"/>, world = local × parent world); the bone keeps its own body's
/// local offset; the root is the pelvis position (cm). The parent of a set is the nearest earlier set of that name.
/// [VERIFIED: the game's loader FUN_100259a70, sampler FUN_100174e00; the whole file parses to its last byte —
/// work/research/rsq/REPORT.md]
/// </summary>
public sealed class HumanoidMotions
{
    public const uint SkeletonChunk = 0x3D000000, MotionsChunk = 0x3DAB;
    public static readonly AssetPath Path = new("Resource.rpk", "humanoid.rsq");
    /// <summary>Slot of the plain standing stance (set Default, key 0; Stand 2 and Idle 2 are the same pose).</summary>
    public const string IdleSlot = "Idle";
    public const string BaseSet = "Default";
    private static readonly ConditionalWeakTable<GameData, HumanoidMotions?> Cache = new();

    public int Bones { get; }
    public IReadOnlyList<string> SlotNames { get; }
    public IReadOnlyList<MotionSet> Sets { get; }

    private HumanoidMotions(int bones, List<string> slots, List<MotionSet> sets)
    {
        Bones = bones;
        SlotNames = slots;
        Sets = sets;
    }

    /// <summary>The game's motions (cached per game); null when the file is missing or does not read.</summary>
    public static HumanoidMotions? Load(GameData game) => Cache.GetValue(game, g =>
    {
        try
        {
            return Parse(g.Read(Path));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or KeyNotFoundException)
        {
            return null;
        }
    });

    public static HumanoidMotions Parse(byte[] file)
    {
        int pos = 0;
        while (pos + 8 <= file.Length)
        {
            uint type = U32(file, pos);
            int size = I32(file, pos + 4);
            if (size < 0 || pos + 8 + size > file.Length)
                throw new InvalidDataException("Файл движений обрезан");
            if (type == MotionsChunk)
                return ParseMotions(file, pos + 8, pos + 8 + size);
            pos += 8 + size;
        }
        throw new InvalidDataException("В файле нет блока движений 0x3DAB");
    }

    private static HumanoidMotions ParseMotions(byte[] f, int p, int end)
    {
        int Need(int n)
        {
            if (n < 0 || p + n > end)
                throw new InvalidDataException("Блок движений обрезан");
            int at = p;
            p += n;
            return at;
        }

        int bones = I32(f, Need(4)), nslots = I32(f, Need(4)), nsets = I32(f, Need(4));
        if (bones is < 1 or > 64 || nslots is < 1 or > 256 || nsets is < 1 or > 256)
            throw new InvalidDataException("Неверные числа в блоке движений");
        var slots = new List<string>(nslots);
        for (int i = 0; i < nslots; i++)
        {
            slots.Add(Text(f, Need(16)));
            Need(8);
        }
        var sets = new List<MotionSet>(nsets);
        for (int s = 0; s < nsets; s++)
        {
            string name = Text(f, Need(16)), parent = Text(f, Need(16));
            var motions = new Motion?[nslots];
            for (int k = 0; k < nslots; k++)
            {
                int n = I32(f, Need(4));
                if (n < 1)
                    continue;
                if (n > 1000)
                    throw new InvalidDataException("Слишком много ключей");
                uint flags = U32(f, Need(4));
                int times = Need(4 * n), roots = Need(12 * n);
                var keys = new MotionKey[n];
                for (int key = 0; key < n; key++)
                {
                    int at = Need(20 * bones);
                    var q = new Quaternion[bones];
                    var fl = new uint[bones];
                    for (int b = 0; b < bones; b++)
                    {
                        int o = at + 20 * b;
                        q[b] = Quaternion.Normalize(new Quaternion(F(f, o), F(f, o + 4), F(f, o + 8), F(f, o + 12)));
                        fl[b] = U32(f, o + 16);
                    }
                    keys[key] = new MotionKey(F(f, times + 4 * key),
                        new Vector3(F(f, roots + 12 * key), F(f, roots + 12 * key + 4), F(f, roots + 12 * key + 8)), q, fl);
                }
                motions[k] = new Motion(slots[k], flags, keys);
            }
            // the parent: the nearest earlier set of that name
            int parentIndex = -1;
            for (int j = sets.Count - 1; j >= 0; j--)
            {
                if (sets[j].Name.Equals(parent, StringComparison.OrdinalIgnoreCase))
                {
                    parentIndex = j;
                    break;
                }
            }
            sets.Add(new MotionSet(name, parent, parentIndex, motions));
        }
        if (p != end)
            throw new InvalidDataException($"Блок движений: лишние байты ({end - p})");
        return new HumanoidMotions(bones, slots, sets);
    }

    /// <summary>The motion of a slot for a set, through the set's parents; null — none.</summary>
    public Motion? Find(string set, string slot)
    {
        int k = SlotNames.ToList().FindIndex(s => s.Equals(slot, StringComparison.OrdinalIgnoreCase));
        if (k < 0)
            return null;
        int i = -1;
        for (int j = Sets.Count - 1; j >= 0; j--)
        {
            if (Sets[j].Name.Equals(set, StringComparison.OrdinalIgnoreCase))
            {
                i = j;
                break;
            }
        }
        if (i < 0)
            i = 0;
        for (int guard = 0; i >= 0 && guard < 64; guard++)
        {
            if (Sets[i].Slots[k] is { } m)
                return m;
            i = Sets[i].ParentIndex;
        }
        return null;
    }

    /// <summary>The standing stance of a set (its Idle, key 0).</summary>
    public MotionKey? Idle(string set = BaseSet, uint style = 0) => Find(set, IdleSlot, style)?.Keys.FirstOrDefault();

    /// <summary>Sets of a way to hold things, by the low 16 bits of a style (0x1002ed0f0) and the additions by its flags (0x1002ed1c0).</summary>
    private static readonly (uint Style, string Set)[] StyleSets =
    [
        (0x1, "One Handed"), (0x3, "1H & Torch"), (0x4, "2W Light"), (0x100, "1H & Shield"), (0x200, "Shield C1"), (0x300, "Shield C2"),
        (0x10, "Two Handed"), (0x20, "2H Light"), (0x30, "Greatsword"), (0x40, "Polearm"),
    ];
    private static readonly (uint Flags, string Set)[] StyleAdditions = [(0x10010000, "Torch"), (0x10020000, "Flaming")];

    /// <summary>
    /// The motion of a slot for a creature with something in its hands (0.9.46) [VERIFIED: code FUN_1002589d0]: the
    /// creature's own chain of sets, over it — the sets named after the way it holds things, looked up below every set of
    /// the chain (ogres have a "One Handed" of their own), over them — "Torch" of the same branch.
    /// <paramref name="style"/> — <see cref="HeldItem.StyleOf"/>; 0 — empty hands.
    /// </summary>
    public Motion? Find(string set, string slot, uint style)
    {
        if (style == 0)
            return Find(set, slot);
        int k = SlotNames.ToList().FindIndex(s => s.Equals(slot, StringComparison.OrdinalIgnoreCase));
        if (k < 0)
            return null;
        var chain = new List<int>();
        for (int i = Math.Max(0, IndexOf(set)); i >= 0 && chain.Count < 64; i = Sets[i].ParentIndex)
            chain.Insert(0, i);
        Motion? motion = null;
        foreach (int i in chain)
            motion = Sets[i].Slots[k] ?? motion;
        var found = new List<(int Set, int Above)>();
        if (StyleSets.FirstOrDefault(s => s.Style == (style & 0xFFFF)).Set is { } name)
            foreach (int above in chain)
                if (Below(above, name) is >= 0 and var hit)
                {
                    found.Add((hit, above));
                    var path = new List<int>();
                    for (int i = hit; i != above && path.Count < 64; i = Sets[i].ParentIndex)
                        path.Insert(0, i);
                    foreach (int i in path)
                        motion = Sets[i].Slots[k] ?? motion;
                }
        foreach (var (flags, addition) in StyleAdditions)
        {
            if ((style & flags) == 0)
                continue;
            int over = -1;
            for (int f = found.Count - 1; f >= 0 && over < 0; f--)
                for (int i = found[f].Set; i != found[f].Above && over < 0; i = Sets[i].ParentIndex)
                    over = Children(i).Where(c => Named(c, addition)).DefaultIfEmpty(-1).First();
            if (over >= 0)
                motion = Sets[over].Slots[k] ?? motion;
        }
        return motion;
    }

    private bool Named(int set, string name) => Sets[set].Name.Equals(name, StringComparison.OrdinalIgnoreCase);
    private int IndexOf(string name) => Enumerable.Range(0, Sets.Count).Where(i => Named(i, name)).DefaultIfEmpty(-1).First();
    private IEnumerable<int> Children(int set) => Enumerable.Range(0, Sets.Count).Where(i => Sets[i].ParentIndex == set);

    /// <summary>A set of that name below another: its own children first, then below each of them (FUN_100259020); −1 — none.</summary>
    private int Below(int set, string name, int depth = 0)
    {
        var children = Children(set).ToList();
        foreach (int c in children)
            if (Named(c, name))
                return c;
        if (depth < 32)
            foreach (int c in children)
                if (Below(c, name, depth + 1) is >= 0 and var hit)
                    return hit;
        return -1;
    }

    private static uint U32(byte[] f, int o) => BinaryPrimitives.ReadUInt32LittleEndian(f.AsSpan(o));
    private static int I32(byte[] f, int o) => BinaryPrimitives.ReadInt32LittleEndian(f.AsSpan(o));
    private static float F(byte[] f, int o) => BinaryPrimitives.ReadSingleLittleEndian(f.AsSpan(o));

    private static string Text(byte[] f, int o)
    {
        var s = f.AsSpan(o, 16);
        int z = s.IndexOf((byte)0);
        return Encoding.Latin1.GetString(z < 0 ? s : s[..z]);
    }
}

/// <summary>
/// Poses a body whose parts are bones numbered 1…18 (humanbase.rfc and the other races' "…base.rfc"): rest
/// world matrices of the parts and their parent numbers in, posed world matrices out.
/// </summary>
public static class BodyPose
{
    /// <summary>
    /// World matrices of a key: each bone turns by the key's quaternion (absolute, in its parent) and keeps its own
    /// rest offset from the parent; the root bone stands at the key's root position (model space, cm).
    /// </summary>
    public static Dictionary<int, Matrix4x4> Pose(IReadOnlyDictionary<int, Matrix4x4> rest, IReadOnlyDictionary<int, int> parentOf,
        MotionKey key)
    {
        var posed = new Dictionary<int, Matrix4x4>();
        Matrix4x4 Of(int bone, int depth)
        {
            if (posed.TryGetValue(bone, out var done))
                return done;
            if (depth > 32 || !rest.TryGetValue(bone, out var r) || bone < 1 || bone > key.Rotations.Length)
                return rest.GetValueOrDefault(bone, Matrix4x4.Identity);
            var rot = Matrix4x4.CreateFromQuaternion(key.Rotations[bone - 1]);
            Matrix4x4 world;
            if (parentOf.TryGetValue(bone, out int parent) && parent > 0 && rest.TryGetValue(parent, out var parentRest)
                && Matrix4x4.Invert(parentRest, out var inv))
            {
                var offset = (r * inv).Translation;
                world = rot * Matrix4x4.CreateTranslation(offset) * Of(parent, depth + 1);
            }
            else
            {
                world = rot * Matrix4x4.CreateTranslation(key.Root);
            }
            posed[bone] = world;
            return world;
        }
        foreach (int bone in rest.Keys)
            Of(bone, 0);
        return posed;
    }
}

/// <summary>
/// Which bones move each vertex of a skin that has no weights of its own (humanmorph.rfc stores morphs, not weights
/// — the 0xEDC0C589 block is 18 joints, 2286 rest points and 11 shape morphs). The kit binds each vertex to the
/// body parts of the base body near it: the nearest part fully, a second part within a few centimetres in part, then
/// the weights are evened out along the mesh twice [the kit's own binding; the game's is not read].
/// </summary>
public sealed class SkinBinding
{
    public const int PerVertex = 4;
    /// <summary>Bone numbers, <see cref="PerVertex"/> per vertex (0 — none).</summary>
    public int[] Bones { get; }
    public float[] Weights { get; }
    public int Count => Bones.Length / PerVertex;

    internal SkinBinding(int[] bones, float[] weights)
    {
        Bones = bones;
        Weights = weights;
    }

    /// <param name="vertices">Skin points in model space.</param>
    /// <param name="indices">Triangles of the skin (for evening out the weights), may be empty.</param>
    /// <param name="parts">Base body parts: bone number and its points in model space.</param>
    /// <param name="blend">Distance (cm) over which a second part shares a vertex.</param>
    public static SkinBinding Compute(IReadOnlyList<Vector3> vertices, IReadOnlyList<uint> indices,
        IReadOnlyList<(int Bone, Vector3[] Points)> parts, float blend = 3f, int smoothing = 2)
    {
        int n = vertices.Count;
        var boneIds = parts.Select(p => p.Bone).Distinct().OrderBy(b => b).ToArray();
        var column = boneIds.Select((b, i) => (b, i)).ToDictionary(x => x.b, x => x.i);
        var full = new float[n, boneIds.Length];
        // weld equal positions so seams of the UV layout get the same weights
        var weld = new int[n];
        var firstAt = new Dictionary<(int, int, int), int>();
        for (int v = 0; v < n; v++)
        {
            var p = vertices[v];
            var k = ((int)MathF.Round(p.X * 100), (int)MathF.Round(p.Y * 100), (int)MathF.Round(p.Z * 100));
            if (!firstAt.TryGetValue(k, out int w))
                firstAt[k] = w = v;
            weld[v] = w;
        }
        Parallel.For(0, n, v =>
        {
            if (weld[v] != v)
                return;
            var p = vertices[v];
            Span<float> d = stackalloc float[boneIds.Length];
            d.Fill(float.MaxValue);
            foreach (var (bone, points) in parts)
            {
                int c = column[bone];
                float best = d[c];
                foreach (var q in points)
                {
                    float dd = Vector3.DistanceSquared(p, q);
                    if (dd < best)
                        best = dd;
                }
                d[c] = best;
            }
            float min = float.MaxValue;
            for (int c = 0; c < d.Length; c++)
            {
                d[c] = MathF.Sqrt(d[c]);
                min = MathF.Min(min, d[c]);
            }
            for (int c = 0; c < d.Length; c++)
            {
                float x = (d[c] - min) / blend;
                full[v, c] = x < 1 ? (1 - x) * (1 - x) : 0;
            }
        });
        for (int v = 0; v < n; v++)
        {
            if (weld[v] != v)
                for (int c = 0; c < boneIds.Length; c++)
                    full[v, c] = full[weld[v], c];
        }
        // even out along the mesh (welded neighbours)
        if (indices.Count >= 3 && smoothing > 0)
        {
            var neighbours = new HashSet<int>[n];
            for (int t = 0; t + 2 < indices.Count; t += 3)
            {
                int a = weld[indices[t]], b = weld[indices[t + 1]], c = weld[indices[t + 2]];
                (neighbours[a] ??= []).UnionWith([b, c]);
                (neighbours[b] ??= []).UnionWith([a, c]);
                (neighbours[c] ??= []).UnionWith([a, b]);
            }
            for (int it = 0; it < smoothing; it++)
            {
                var next = (float[,])full.Clone();
                for (int v = 0; v < n; v++)
                {
                    if (weld[v] != v || neighbours[v] is not { Count: > 0 } nb)
                        continue;
                    for (int c = 0; c < boneIds.Length; c++)
                    {
                        float sum = full[v, c];
                        foreach (int u in nb)
                            sum += full[u, c];
                        next[v, c] = sum / (nb.Count + 1);
                    }
                }
                for (int v = 0; v < n; v++)
                    for (int c = 0; c < boneIds.Length; c++)
                        full[v, c] = next[weld[v], c];
            }
        }
        // keep the strongest four, normalised
        var bones = new int[n * PerVertex];
        var weights = new float[n * PerVertex];
        var order = new int[boneIds.Length];
        for (int v = 0; v < n; v++)
        {
            for (int c = 0; c < order.Length; c++)
                order[c] = c;
            int vv = v;
            Array.Sort(order, (x, y) => full[vv, y].CompareTo(full[vv, x]));
            float sum = 0;
            for (int j = 0; j < PerVertex && j < order.Length; j++)
                sum += full[v, order[j]];
            for (int j = 0; j < PerVertex && j < order.Length; j++)
            {
                float w = sum > 0 ? full[v, order[j]] / sum : j == 0 ? 1 : 0;
                if (w <= 0)
                    continue;
                bones[v * PerVertex + j] = boneIds[order[j]];
                weights[v * PerVertex + j] = w;
            }
        }
        return new SkinBinding(bones, weights);
    }

    /// <summary>
    /// The skin matrix of each vertex: Σ weight · (rest⁻¹ × posed) of its bones; bones without a pose stay still.
    /// </summary>
    public Matrix4x4 MatrixOf(int vertex, IReadOnlyDictionary<int, Matrix4x4> skin)
    {
        var m = new Matrix4x4();
        float total = 0;
        for (int j = 0; j < PerVertex; j++)
        {
            int b = Bones[vertex * PerVertex + j];
            float w = Weights[vertex * PerVertex + j];
            if (b == 0 || w <= 0 || !skin.TryGetValue(b, out var s))
                continue;
            m += s * w;
            total += w;
        }
        return total > 0 ? m * (1 / total) : Matrix4x4.Identity;
    }

    /// <summary>rest⁻¹ × posed for every bone that has both.</summary>
    public static Dictionary<int, Matrix4x4> SkinMatrices(IReadOnlyDictionary<int, Matrix4x4> rest, IReadOnlyDictionary<int, Matrix4x4> posed)
    {
        var result = new Dictionary<int, Matrix4x4>();
        foreach (var (bone, r) in rest)
        {
            if (posed.TryGetValue(bone, out var p) && Matrix4x4.Invert(r, out var inv))
                result[bone] = inv * p;
        }
        return result;
    }
}
