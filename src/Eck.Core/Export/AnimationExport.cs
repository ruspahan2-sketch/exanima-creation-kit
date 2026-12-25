using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Characters;
using Eck.Core.Diagnostics;
using Eck.Core.IO;
using Eck.Core.Models;
using SharpGLTF.Geometry;
using SharpGLTF.Geometry.VertexTypes;
using SharpGLTF.Materials;
using SharpGLTF.Scenes;

namespace Eck.Core.Export;

/// <summary>One motion of an exported body: its name in the file, the set and the slot of <c>humanoid.rsq</c> it comes from.</summary>
public sealed record ExportedMotion(string Name, string Set, Motion Motion);

/// <summary>What <see cref="AnimationExport.Save"/> wrote.</summary>
public sealed record AnimationExportResult(string File, string Race, int Bones, int Vertices, IReadOnlyList<ExportedMotion> Motions);

/// <summary>
/// The motions of people and creatures as a GLB (spec §12.3, 0.9.50): the body of a race on its 18 bones, bent with the weights the
/// game works out (<see cref="BodyWeights"/>), and the motions of <c>humanoid.rsq</c> as animations of those bones. A key holds a
/// bone's whole turn in its parent and the place of the pelvis; the game goes between keys by the shortest turn, as glTF does; its
/// time unit is taken for 1/100 s (a walk of 1.2 m/s — research/evidence/humanoid_rsq_report.md §4.1). The first key's time is the
/// time the game blends into it: here the motion starts at it, and one that loops comes back to it in that time.
/// </summary>
public static class AnimationExport
{
    /// <summary>Ways to hold things that have motions of their own: the kit's name, the game's sets, the style of <see cref="HumanoidMotions.Find(string, string, uint)"/>.</summary>
    public static readonly IReadOnlyList<(string Key, string Title, uint Style)> Holds =
    [
        ("empty", "без оружия", 0), ("one", "одной рукой", 0x1), ("shield", "одной рукой и щит", 0x100), ("torch", "одной рукой и факел", 0x3), ("two-weapons", "два оружия", 0x4),
        ("two", "двуручный топор", 0x10), ("two-blade", "двуручный меч", 0x20), ("greatsword", "большой меч", 0x30), ("pole", "древковое", 0x40),
    ];

    private const float Second = 100f;

    /// <summary>The race whose body a file is (<c>humanbase.rfc</c>…: the first race with it), the human for the motions themselves; null — neither.</summary>
    public static int? RaceOf(GameData game, AssetPath path) =>
        path == HumanoidMotions.Path ? 1
        : path.Entry.EndsWith("base.rfc", StringComparison.OrdinalIgnoreCase) && path.Package.Equals(HumanoidMotions.Path.Package, StringComparison.OrdinalIgnoreCase)
            ? RaceTable.Load(game).Values.OrderBy(r => r.Id).FirstOrDefault(r => r.BodyPath == path)?.Id : null;

    /// <summary>The motions a race has with something in its hands, slot by slot (a slot the race has no motion for is left out).</summary>
    public static List<ExportedMotion> MotionsOf(HumanoidMotions motions, string set, uint style = 0) =>
        motions.SlotNames.Select(slot => (Slot: slot, Motion: motions.Find(set, slot, style))).Where(m => m.Motion != null)
            .Select(m => new ExportedMotion(m.Slot, set, m.Motion!)).ToList();

    /// <summary>Every motion the file has, each under «set — slot» (a set's own ones only, not those of its parent).</summary>
    public static List<ExportedMotion> All(HumanoidMotions motions)
    {
        var list = new List<ExportedMotion>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var set in motions.Sets)
            foreach (var motion in set.Slots.OfType<Motion>())
            {
                string name = $"{set.Name} — {motion.Slot}";
                // sets of the same name below different parents: «Golem / One Handed — Stab»
                if (names.Contains(name))
                    name = $"{set.Parent} / {name}";
                for (int k = 2; !names.Add(name); k++)
                    name = $"{set.Name} — {motion.Slot} ({k})";
                list.Add(new ExportedMotion(name, set.Name, motion));
            }
        return list;
    }

    /// <summary>
    /// Writes the body of a race with <paramref name="motions"/> (null — all of its own, empty-handed) to a .glb file.
    /// </summary>
    public static AnimationExportResult Save(GameData game, int raceId, string file, IReadOnlyList<ExportedMotion>? motions = null, float scale = ModelExport.DefaultScale)
    {
        SafeFiles.EnsureWritable(file);
        var race = RaceTable.Load(game).GetValueOrDefault(raceId) ?? throw new ArgumentException($"Расы {raceId} в игре нет");
        var all = HumanoidMotions.Load(game) ?? throw new InvalidDataException("Движения игры (Resource.rpk/humanoid.rsq) не читаются");
        motions ??= MotionsOf(all, race.MotionSet);
        var bodyPath = race.BodyPath;
        var body = game.ReadModel(bodyPath);
        var skeleton = BodySkeleton.From(body);
        if (skeleton.Rest.Count == 0)
            throw new InvalidDataException($"У тела {bodyPath} нет костей");
        // people and ancients draw a skin over the parts of the body, others — the parts
        var skinPath = bodyPath with { Entry = bodyPath.Entry.Replace("base.rfc", "morph.rfc", StringComparison.OrdinalIgnoreCase) };
        bool skinned = skinPath != bodyPath && game.FindEntry(skinPath) != null;
        var shape = ModelBuilder.Build(skinned ? game.ReadModel(skinPath) : body);

        // the bones: rest pose as the file has it
        var root = new NodeBuilder(race.Name);
        var numbers = skeleton.Rest.Keys.OrderBy(b => b).ToList();
        var names = body.Nodes.Select(n => n.Name.Text.Trim()).Where(n => BodySkeleton.Number(n) > 0).GroupBy(BodySkeleton.Number).ToDictionary(g => g.Key, g => g.First());
        var nodes = new Dictionary<int, NodeBuilder>();
        NodeBuilder Bone(int number)
        {
            if (nodes.TryGetValue(number, out var made))
                return made;
            int parent = skeleton.Parent.GetValueOrDefault(number);
            var on = parent > 0 && skeleton.Rest.ContainsKey(parent) ? Bone(parent) : root;
            var local = skeleton.Rest[number];
            if (parent > 0 && skeleton.Rest.TryGetValue(parent, out var above) && Matrix4x4.Invert(above, out var back))
                local *= back;
            var node = on.CreateNode(names.GetValueOrDefault(number, number.ToString("00")));
            node.WithLocalRotation(Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(local with { M41 = 0, M42 = 0, M43 = 0 })));
            node.WithLocalTranslation(local.Translation * scale);
            return nodes[number] = node;
        }
        foreach (int number in numbers)
            Bone(number);
        var index = numbers.Select((b, i) => (b, i)).ToDictionary(x => x.b, x => x.i);

        // the surface bends with the parts of the body under it
        var weights = BodyWeights.From(body, skeleton);
        var source = new GameTextureSource(game, body, bodyPath);
        var materials = new Dictionary<string, MaterialBuilder>(StringComparer.OrdinalIgnoreCase);
        var mesh = new MeshBuilder<VertexPositionNormal, VertexTexture1, VertexJoints4>(race.Name);
        int vertices = 0;
        foreach (var part in shape.Parts)
        {
            int own = skinned ? 0 : BodySkeleton.Number(part.Name);
            foreach (var s in part.Surfaces)
            {
                // «_null» — caps of the parts no one sees
                if (s.Material.StartsWith("_null", StringComparison.OrdinalIgnoreCase))
                    continue;
                var at = s.Positions.Select(p => Vector3.Transform(p, part.World)).ToArray();
                var bound = weights.Bind(at, out _, own > 0 ? _ => own : null);
                var prim = mesh.UsePrimitive(Material(s.Material));
                var points = new VertexBuilder<VertexPositionNormal, VertexTexture1, VertexJoints4>[at.Length];
                for (int v = 0; v < at.Length; v++)
                {
                    var n = Vector3.Normalize(Vector3.TransformNormal(s.Normals[v], part.World));
                    var uv = s.Uvs?[v] ?? Vector2.Zero;
                    var joints = new List<(int, float)>(4);
                    for (int k = 0; k < SkinBinding.PerVertex; k++)
                        if (bound.Weights[v * SkinBinding.PerVertex + k] is > 0 and var w && index.TryGetValue(bound.Bones[v * SkinBinding.PerVertex + k], out int joint))
                            joints.Add((joint, w));
                    if (joints.Count == 0)
                        joints.Add((index.GetValueOrDefault(own, 0), 1f));
                    points[v] = new(new VertexPositionNormal(at[v] * scale, float.IsFinite(n.X) ? n : Vector3.UnitY), new VertexTexture1(new Vector2(uv.X, 1f - uv.Y)), new VertexJoints4(joints.ToArray()));
                }
                vertices += points.Length;
                for (int t = 0; t + 2 < s.Indices.Length; t += 3)
                    prim.AddTriangle(points[s.Indices[t]], points[s.Indices[t + 1]], points[s.Indices[t + 2]]);
            }
        }

        var written = new HashSet<string>(StringComparer.Ordinal);
        foreach (var m in motions)
        {
            if (!written.Add(m.Name))
                throw new ArgumentException($"Два движения с именем «{m.Name}»");
            Add(m);
        }
        var scene = new SceneBuilder(race.Name);
        scene.AddSkinnedMesh(mesh, Matrix4x4.Identity, numbers.Select(b => nodes[b]).ToArray());
        var bytes = scene.ToGltf2().WriteGLB();
        SafeFiles.WriteAllBytes(file, bytes.ToArray());
        Log.Info("export", $"Движения сохранены: {file} (раса {race.Name}, костей {numbers.Count}, движений {motions.Count}, вершин {vertices})");
        return new AnimationExportResult(file, race.Name, numbers.Count, vertices, motions);

        void Add(ExportedMotion m)
        {
            var keys = m.Motion.Keys;
            float start = keys[0].Time;
            var times = keys.Select(k => (k.Time - start) / Second).ToList();
            foreach (int bone in numbers)
            {
                if (bone > keys[0].Rotations.Length)
                    continue;
                var turn = nodes[bone].UseRotation(m.Name);
                for (int k = 0; k < keys.Count; k++)
                    turn.WithPoint(times[k], keys[k].Rotations[bone - 1]);
                if (m.Motion.Loops && start > 0)
                    turn.WithPoint(times[^1] + start / Second, keys[0].Rotations[bone - 1]);
            }
            // only the pelvis moves in its parent; the others keep their places on it
            int hips = numbers.FirstOrDefault(b => skeleton.Parent.GetValueOrDefault(b) == 0);
            if (hips == 0)
                return;
            var way = nodes[hips].UseTranslation(m.Name);
            for (int k = 0; k < keys.Count; k++)
                way.WithPoint(times[k], keys[k].Root * scale);
            if (m.Motion.Loops && start > 0)
                way.WithPoint(times[^1] + start / Second, keys[0].Root * scale);
        }

        MaterialBuilder Material(string name)
        {
            if (materials.TryGetValue(name, out var m))
                return m;
            m = new MaterialBuilder(name.Length > 0 ? name : "default").WithDoubleSide(true).WithMetallicRoughnessShader().WithMetallicRoughness(0f, 0.8f);
            // the picture as the file has it: the game darkens skin by a creature's own colour and lights it stronger for that
            if (source.Get(name) is { } image)
            {
                m.WithChannelImage(KnownChannel.BaseColor, ImageBuilder.From(new SharpGLTF.Memory.MemoryImage(image.Png), image.Name));
                if (image.HasAlpha)
                    m.WithAlpha(SharpGLTF.Materials.AlphaMode.MASK, 0.5f);
            }
            else
                m.WithBaseColor(ModelExport.ColorFor(name));
            return materials[name] = m;
        }
    }
}
