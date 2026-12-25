using System.Text.Json;
using Eck.Core.Assets;
using Eck.Core.Characters;
using Eck.Core.Diagnostics;
using Eck.Core.Export;

namespace Eck.Core.Motions;

/// <summary>Movements out of files of other programs: Blender reads them in the background (a file of its own, FBX, glTF, BVH), the kit fits what moves to the game's body.</summary>
public static class MotionImport
{
    public static readonly string[] Extensions = [".blend", ".fbx", ".glb", ".gltf", ".bvh"];

    private static readonly AssetPath HumanBody = new("Resource.rpk", "humanbase.rfc");
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<GameData, MotionBody> Bodies = new();

    /// <summary>The body of a man, which the movements are fitted to.</summary>
    public static MotionBody Body(GameData game) => Bodies.GetValue(game, g => new MotionBody(BodySkeleton.From(g.ReadModel(HumanBody))));

    // the skeleton that moves (of several the one with the most of the bones asked for), all its movements by name, the matrices of the bones that matter
    private const string DumpScript = """
        import bpy, sys, json, re
        args = sys.argv[sys.argv.index("--") + 1:]
        source, out, wanted, action = args[0], args[1], args[2].split(","), args[3] if len(args) > 3 else ""
        kind = source.lower().rsplit(".", 1)[-1]
        if kind != "blend":
            for o in list(bpy.data.objects):
                bpy.data.objects.remove(o, do_unlink=True)
            bpy.context.scene.render.fps = 60
            bpy.context.scene.render.fps_base = 1
            if kind == "fbx":
                try:
                    bpy.ops.import_scene.fbx(filepath=source)
                except (AttributeError, RuntimeError):
                    bpy.ops.wm.fbx_import(filepath=source)
            elif kind == "bvh":
                bpy.ops.import_anim.bvh(filepath=source, update_scene_fps=True)
            else:
                bpy.ops.import_scene.gltf(filepath=source)
        scene = bpy.context.scene
        def plain(name):
            s = re.sub("[^a-z0-9]", "", name.rsplit(":", 1)[-1].lower())
            m = re.match("^(0[1-9]|1[0-8])([a-z].*)$", s)
            return m.group(2) if m else s
        def asked(bone):
            p = plain(bone.name)
            return any(p.endswith(w) for w in wanted)
        arms = [o for o in bpy.data.objects if o.type == "ARMATURE"]
        if not arms:
            sys.exit("ECK: no armature")
        def moves(o):
            d = o.animation_data
            return bool(d and (d.action or any(t.strips for t in d.nla_tracks)))
        arm = max(arms, key=lambda o: (moves(o), sum(asked(b) for b in o.data.bones)))
        for o in list(bpy.data.objects):
            if o.type == "MESH":
                bpy.data.objects.remove(o, do_unlink=True)
        def fits(a):
            curves = []
            try:
                curves = list(a.fcurves)
            except AttributeError:
                pass
            if not curves:
                for l in getattr(a, "layers", []):
                    for s in l.strips:
                        for b in getattr(s, "channelbags", []):
                            curves += list(b.fcurves)
            return any(c.data_path.startswith("pose.bones") for c in curves)
        actions = [a for a in bpy.data.actions if fits(a)]
        data = arm.animation_data or arm.animation_data_create()
        chosen = next((a for a in actions if a.name == action), None) if action else data.action
        if chosen is None and not any(t.strips for t in data.nla_tracks):
            chosen = max(actions, key=lambda a: a.frame_range[1] - a.frame_range[0], default=None)
        if chosen is not None:
            if data.action is not chosen:
                data.action = chosen
            for t in data.nla_tracks:
                t.mute = True
            slots = getattr(data, "action_suitable_slots", None)
            if slots and getattr(data, "action_slot", None) is None:
                data.action_slot = slots[0]
            first, last = (int(round(v)) for v in chosen.frame_range)
        else:
            first, last = scene.frame_start, scene.frame_end
        if last - first < 1:
            sys.exit("ECK: no movement")
        last = min(last, first + 3000)
        arm.data.pose_position = "POSE"
        keep = set()
        for b in arm.data.bones:
            if asked(b):
                while b is not None and b.name not in keep:
                    keep.add(b.name)
                    b = b.parent
        bones = [b for b in arm.data.bones if b.name in keep]
        names = [b.name for b in bones]
        place = {n: i for i, n in enumerate(names)}
        def flat(m):
            return [round(m[r][c], 6) for r in range(3) for c in range(4)]
        def all_of(get):
            r = []
            for b in bones:
                r += flat(get(b))
            return r
        rest = all_of(lambda b: arm.matrix_world @ b.matrix_local)
        frames = []
        for f in range(first, last + 1):
            scene.frame_set(f)
            pose = arm.pose.bones
            frames.append(all_of(lambda b: arm.matrix_world @ pose[b.name].matrix))
        with open(out, "w", encoding="utf-8") as w:
            json.dump(dict(fps=scene.render.fps / scene.render.fps_base, action=chosen.name if chosen else "", bones=names,
                           actions=[dict(name=a.name, frames=int(round(a.frame_range[1] - a.frame_range[0])) + 1) for a in actions],
                           parents=[place.get(b.parent.name, -1) if b.parent else -1 for b in bones], rest=rest, frames=frames), w)
        """;

    /// <summary>Reads a file's movement (<paramref name="action"/> — which of its movements; null — the one it is open with). Takes some seconds: not in the thread of the windows.</summary>
    public static SourceMotion Read(string file, string? action = null, TimeSpan? wait = null)
    {
        if (!File.Exists(file))
            throw new FileNotFoundException($"файла нет: {file}");
        var kind = Path.GetExtension(file);
        if (!Extensions.Contains(kind, StringComparer.OrdinalIgnoreCase))
            throw new InvalidDataException($"движения берутся из файлов {string.Join(", ", Extensions)}, а это {kind}");
        var exe = BlenderApp.Find() ?? throw new InvalidDataException("файл читает Блендер, а его на этом компьютере не нашлось");
        var dir = Path.Combine(Path.GetTempPath(), "ExanimaCreationKit", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var json = Path.Combine(dir, "motion.json");
            BlenderApp.Run(exe, kind.Equals(".blend", StringComparison.OrdinalIgnoreCase) ? Path.GetFullPath(file) : null, "read_motion.py", DumpScript, json, wait,
                Path.GetFullPath(file), json, string.Join(',', SourceMotion.Endings), action ?? "");
            var motion = SourceMotion.Parse(File.ReadAllBytes(json));
            Log.Info("motions", $"{Path.GetFileName(file)}: {motion}");
            return motion;
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or IndexOutOfRangeException)
        {
            throw new InvalidDataException($"Блендер отдал движение не так, как ждёт комплект: {ex.Message}", ex);
        }
        finally
        {
            try
            {
                Directory.Delete(dir, recursive: true);
            }
            catch (IOException)
            {
                // temporary files of the next run are other ones
            }
        }
    }
}
