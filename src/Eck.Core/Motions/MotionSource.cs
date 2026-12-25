using System.Globalization;
using System.Numerics;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Eck.Core.Motions;

/// <summary>A movement a file has: its name there and how many frames of the file it goes.</summary>
public sealed record SourceAction(string Name, int Frames);

/// <summary>
/// A skeleton that moves, as Blender gives it (<see cref="MotionImport"/>): the bones, how they are at rest and at each frame — matrices in the axes of the game
/// (rows: right -X, up +Y, forward +Z; centimetres).
/// </summary>
public sealed class SourceMotion
{
    public float Fps { get; init; } = 30;
    /// <summary>The movement of the file that was read, and all it has.</summary>
    public string Action { get; init; } = "";
    public IReadOnlyList<SourceAction> Actions { get; init; } = [];
    public IReadOnlyList<string> Bones { get; init; } = [];
    public IReadOnlyList<int> Parents { get; init; } = [];
    public IReadOnlyList<Matrix4x4> Rest { get; init; } = [];
    public IReadOnlyList<Matrix4x4[]> Frames { get; init; } = [];

    /// <summary>Reads what the script of <see cref="MotionImport"/> wrote.</summary>
    public static SourceMotion Parse(byte[] json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        // Blender's world: metres, up +Z, forward -Y; twelve numbers — three rows of a matrix whose columns are the axes of the bone and its place
        static Matrix4x4 Game(JsonElement m, int at)
        {
            float V(int row, int column) => m[at + row * 4 + column].GetSingle();
            Vector3 Axis(int c) => new(V(0, c), V(2, c), -V(1, c));
            var (x, y, z, t) = (Axis(0), Axis(1), Axis(2), Axis(3) * 100);
            return new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, t.X, t.Y, t.Z, 1);
        }
        var bones = root.GetProperty("bones").EnumerateArray().Select(b => b.GetString() ?? "").ToList();
        Matrix4x4[] All(JsonElement m) => Enumerable.Range(0, bones.Count).Select(i => Game(m, i * 12)).ToArray();
        return new SourceMotion
        {
            Fps = root.GetProperty("fps").GetSingle(),
            Action = root.GetProperty("action").GetString() ?? "",
            Actions = root.GetProperty("actions").EnumerateArray().Select(a => new SourceAction(a.GetProperty("name").GetString() ?? "", a.GetProperty("frames").GetInt32())).ToList(),
            Bones = bones,
            Parents = root.GetProperty("parents").EnumerateArray().Select(p => p.GetInt32()).ToList(),
            Rest = All(root.GetProperty("rest")),
            Frames = root.GetProperty("frames").EnumerateArray().Select(All).ToList(),
        };
    }

    // ---------------------------------------------------------------- which bone is which

    /// <summary>The bones that are known by their names; the belly, the chest and the pelvis are found by how those hang together.</summary>
    private static readonly (int Bone, string[] Names)[] Known =
    [
        (MotionBody.Head, ["head"]),
        .. Sides(MotionBody.RightThigh, MotionBody.LeftThigh, "{side}upleg", "{side}upperleg", "{side}thigh", "thigh{s}", "{s}thigh", "upperleg{s}", "{s}upperleg", "upleg{s}", "{side}hip", "ruleg|luleg"),
        .. Sides(MotionBody.RightShin, MotionBody.LeftShin, "{side}leg", "{side}lowerleg", "{side}shin", "{side}calf", "{side}knee", "shin{s}", "calf{s}", "{s}calf", "lowerleg{s}", "{s}lowerleg", "rlleg|llleg"),
        .. Sides(MotionBody.RightFoot, MotionBody.LeftFoot, "{side}foot", "{side}ankle", "foot{s}", "{s}foot"),
        .. Sides(MotionBody.RightForearm, MotionBody.LeftForearm, "{side}forearm", "{side}lowerarm", "{side}elbow", "forearm{s}", "lowerarm{s}", "{s}forearm", "{s}lowerarm", "rfarm|lfarm"),
        .. Sides(MotionBody.RightArm, MotionBody.LeftArm, "{side}upperarm", "{side}arm", "upperarm{s}", "{s}upperarm", "ruarm|luarm"),
        .. Sides(MotionBody.RightHand, MotionBody.LeftHand, "{side}hand", "{side}wrist", "hand{s}", "{s}hand"),
        .. Sides(MotionBody.RightShoulder, MotionBody.LeftShoulder, "{side}shoulder", "{side}clavicle", "{side}collar", "clavicle{s}", "{s}clavicle", "shoulder{s}", "rshld|lshld"),
    ];

    private static IEnumerable<(int, string[])> Sides(int right, int left, params string[] names)
    {
        string Of(string n, bool r) => n.Contains('|') ? n.Split('|')[r ? 0 : 1] : n.Replace("{side}", r ? "right" : "left").Replace("{s}", r ? "r" : "l");
        yield return (right, names.Select(n => Of(n, true)).ToArray());
        yield return (left, names.Select(n => Of(n, false)).ToArray());
    }

    /// <summary>All the endings a bone's name may have to be asked for by the script: the others (fingers, hair, twists) are left in Blender.</summary>
    internal static IEnumerable<string> Endings => Known.SelectMany(k => k.Names);

    /// <summary>A name without what programs put before and between: «mixamorig:LeftUpLeg», «DEF-thigh.L», «05LULeg».</summary>
    internal static string Plain(string name) => Regex.Replace(name[(name.LastIndexOf(':') + 1)..].ToLowerInvariant(), "[^a-z0-9]", "") is var s && Regex.Match(s, "^(0[1-9]|1[0-8])([a-z].*)$") is { Success: true } m
        ? m.Groups[2].Value : s;

    private static readonly IReadOnlyDictionary<int, string> Called = new Dictionary<int, string>
    {
        [MotionBody.Head] = "голова", [MotionBody.RightThigh] = "правое бедро", [MotionBody.LeftThigh] = "левое бедро", [MotionBody.RightShin] = "правая голень", [MotionBody.LeftShin] = "левая голень",
        [MotionBody.RightFoot] = "правая стопа", [MotionBody.LeftFoot] = "левая стопа", [MotionBody.RightArm] = "правое плечо", [MotionBody.LeftArm] = "левое плечо", [MotionBody.RightForearm] = "правое предплечье",
        [MotionBody.LeftForearm] = "левое предплечье", [MotionBody.RightHand] = "правая кисть", [MotionBody.LeftHand] = "левая кисть",
    };

    /// <summary>
    /// The bone of the file for each of the game's eighteen (the place in <see cref="Bones"/>). Throws, naming what is not there, when it is no skeleton of a man.
    /// </summary>
    public Dictionary<int, int> Match()
    {
        var plain = Bones.Select(Plain).ToList();
        var found = new Dictionary<int, int>();
        var taken = new HashSet<int>();
        // whole names before endings («thigh.L» before «twist_thigh.L»), a longer ending before a shorter one («forearm.l» is no «arm.l»)
        foreach (bool whole in new[] { true, false })
            foreach (var (bone, names) in Known)
                foreach (var n in names.OrderByDescending(n => n.Length))
                {
                    if (found.ContainsKey(bone))
                        break;
                    int at = plain.FindIndex(p => whole ? p == n : p.EndsWith(n, StringComparison.Ordinal));
                    while (at >= 0 && taken.Contains(at))
                        at = plain.FindIndex(at + 1, p => whole ? p == n : p.EndsWith(n, StringComparison.Ordinal));
                    if (at >= 0)
                        taken.Add(found[bone] = at);
                }
        var missing = Called.Where(c => !found.ContainsKey(c.Key)).Select(c => c.Value).ToList();
        if (missing.Count > 0)
            throw new InvalidDataException($"в файле нет скелета человека или кости названы непривычно; не нашлось: {string.Join(", ", missing.Take(4))}{(missing.Count > 4 ? $" и ещё {missing.Count - 4}" : "")}. " +
                                           "Подходят имена костей Mixamo, Блендера (Rigify), Unreal и самой игры");
        List<int> Up(int bone)
        {
            var way = new List<int>();
            for (int b = bone; b >= 0 && b < Parents.Count && way.Count < 64; b = Parents[b])
                way.Add(b);
            return way;
        }
        int Common(int a, int b) => Up(a).Intersect(Up(b)).Cast<int?>().FirstOrDefault() ?? -1;
        int pelvis = Common(found[MotionBody.RightThigh], found[MotionBody.LeftThigh]);
        int chest = Common(found.GetValueOrDefault(MotionBody.RightShoulder, found[MotionBody.RightArm]), found.GetValueOrDefault(MotionBody.LeftShoulder, found[MotionBody.LeftArm]));
        if (pelvis < 0 || chest < 0 || pelvis == chest)
            throw new InvalidDataException("в файле нет таза и груди: бёдра и руки ни к чему общему не приходят");
        var spine = Up(chest).TakeWhile(b => b != pelvis).ToList();
        found[MotionBody.Pelvis] = pelvis;
        found[MotionBody.Chest] = chest;
        // the lowest bone of the back; a back of one bone is both
        found[MotionBody.Belly] = spine.Count > 0 ? spine[^1] : chest;
        // without collar bones they go with the chest
        found.TryAdd(MotionBody.RightShoulder, chest);
        found.TryAdd(MotionBody.LeftShoulder, chest);
        return found;
    }

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"«{Action}»: {Frames.Count} кадров по {Fps:0.##} в секунду, костей {Bones.Count}");
}
