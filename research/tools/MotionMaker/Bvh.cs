using System.Globalization;
using System.Numerics;

namespace MotionMaker;

/// <summary>A file of motion capture (.bvh): the joints as they hang together, and where they are and how they are turned in each frame. Centimetres of the file, Y up.</summary>
internal sealed class Bvh
{
    private sealed record Joint(string Name, int Parent, Vector3 Offset, string[] Channels);

    private readonly List<Joint> _joints = [];
    public float Fps { get; private init; }
    /// <summary>For each frame each joint: its place, its turn against the axes of the file.</summary>
    public List<(Vector3 At, Quaternion Turn)[]> Frames { get; } = [];
    public IReadOnlyList<string> Names => _joints.Select(j => j.Name).ToList();
    public int Parent(int joint) => _joints[joint].Parent;
    public int Of(string name) => _joints.FindIndex(j => j.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is >= 0 and var i ? i : throw new InvalidDataException($"there is no joint «{name}»: {string.Join(" ", Names)}");

    public static Bvh Read(string path)
    {
        var words = File.ReadAllText(path).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        int at = 0;
        float Number(string w) => float.Parse(w, CultureInfo.InvariantCulture);
        var joints = new List<Joint>();
        var open = new Stack<int>();
        while (words[at] != "MOTION")
            switch (words[at])
            {
                case "ROOT" or "JOINT":
                    joints.Add(new Joint(words[at + 1], open.Count > 0 ? open.Peek() : -1, default, []));
                    at += 2;
                    break;
                case "End":
                    joints.Add(new Joint(joints[open.Peek()].Name + "_end", open.Peek(), default, []));
                    at += 2;
                    break;
                case "{":
                    open.Push(joints.Count - 1);
                    at++;
                    break;
                case "}":
                    open.Pop();
                    at++;
                    break;
                case "OFFSET":
                    joints[open.Peek()] = joints[open.Peek()] with { Offset = new Vector3(Number(words[at + 1]), Number(words[at + 2]), Number(words[at + 3])) };
                    at += 4;
                    break;
                case "CHANNELS":
                    int n = int.Parse(words[at + 1]);
                    joints[open.Peek()] = joints[open.Peek()] with { Channels = words[(at + 2)..(at + 2 + n)] };
                    at += 2 + n;
                    break;
                default:
                    at++;
                    break;
            }
        // MOTION Frames: n Frame Time: t
        int frames = int.Parse(words[at + 2]);
        var bvh = new Bvh { Fps = 1 / Number(words[at + 5]) };
        bvh._joints.AddRange(joints);
        at += 6;
        for (int f = 0; f < frames; f++)
        {
            var row = new (Vector3 At, Quaternion Turn)[joints.Count];
            for (int j = 0; j < joints.Count; j++)
            {
                var (place, turn) = (joints[j].Offset, Quaternion.Identity);
                bool moved = false;
                foreach (var c in joints[j].Channels)
                {
                    float v = Number(words[at++]);
                    if (c.EndsWith("position", StringComparison.Ordinal))
                    {
                        if (!moved)
                            (place, moved) = (Vector3.Zero, true);
                        place += c[0] switch { 'X' => new Vector3(v, 0, 0), 'Y' => new Vector3(0, v, 0), _ => new Vector3(0, 0, v) };
                    }
                    else
                        // (the first channel is the outermost turn)
                        turn *= Quaternion.CreateFromAxisAngle(c[0] switch { 'X' => Vector3.UnitX, 'Y' => Vector3.UnitY, _ => Vector3.UnitZ }, v * MathF.PI / 180);
                }
                row[j] = joints[j].Parent is >= 0 and var p ? (row[p].At + Vector3.Transform(place, row[p].Turn), Quaternion.Normalize(row[p].Turn * turn)) : (place, Quaternion.Normalize(turn));
            }
            bvh.Frames.Add(row);
        }
        return bvh;
    }
}
