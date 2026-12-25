using System.Globalization;
using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Export;
using Eck.Core.Game;
using Eck.Core.Motions;

namespace MotionMaker;

/// <summary>
/// The kit's movements of close combat out of open motion capture: the Open Motion Project by ACCAD, The Ohio State University (https://accad.osu.edu/research/motion-lab/mocap-system-and-data), Creative Commons
/// Attribution 3.0. A movement is written down as pieces of its files (<see cref="Recipes"/>); this program fits them to the game's body, joins them and writes the .emc of the kit
/// (src/Eck.Core/Motions/Ready). The files themselves are not in the kit: they are asked for by the folder they have been unpacked into (Male2_bvh.zip).
/// <code>
///   MotionMaker facts                                      the movements the kit has now: length, when it strikes, how far and how high, how far he goes
///   MotionMaker look &lt;bvh folder&gt; NAME…                    the same of whole files
///   MotionMaker sheet &lt;bvh folder&gt; &lt;out.png&gt; NAME FROM TO EVERY [side|front]      frames of a file (or kit:KEY, or made:KEY) side by side
///   MotionMaker make &lt;bvh folder&gt; &lt;out folder&gt; [KEY…]       writes them
/// </code>
/// The game is found by ECK_GAME_DIR: its human body is what they are fitted to.
/// </summary>
internal static class Program
{
    private static MotionBody _body = null!;
    private static string _folder = "";
    private static readonly Dictionary<string, MotionClip> Fitted = new(StringComparer.OrdinalIgnoreCase);

    private static int Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        var install = GameInstall.TryOpen(Environment.GetEnvironmentVariable("ECK_GAME_DIR") ?? "", out var why) ?? throw new IOException(why);
        using var game = GameData.Open(install);
        _body = MotionImport.Body(game);
        switch (args.FirstOrDefault())
        {
            case "facts":
                foreach (var (key, name, _) in MotionEdits.Ready)
                    if (MotionEdits.Has(key))
                        Say(key, MotionEdits.OfKit(key, _body));
                return 0;
            case "feet":
                // where the feet are when it begins and when it ends, against where he looks: ahead, to his left
                _folder = args[1];
                foreach (var name in args.Skip(2))
                {
                    var l = Named(name);
                    var cut = MotionCut.Of(l.Clip, l.Motion, _body);
                    string At(int i) => string.Join(", ", new[] { (MotionBody.LeftFoot, "left"), (MotionBody.RightFoot, "right") }.Select(b => _body.Places(cut.Frames[i])[b.Item1 - 1] is var p ? $"{b.Item2} {p.Z - cut.Frames[i].Root.Z:0} {p.X - cut.Frames[i].Root.X:0} h {p.Y:0}" : ""));
                    Console.WriteLine($"{name,-20} begins {At(0)}   ends {At(cut.Frames.Count - 1)}");
                }
                return 0;
            case "path":
            {
                // frame by frame: the pelvis, the feet, the hands: ahead, to his left, high
                _folder = args[1];
                var l = Named(args[2]);
                var frames = Recipes.Turned(l.Clip.Frames, -MotionFacts.Looks(l.Clip.Frames[int.Parse(args[3]) - 1], _body, false));
                var zero = frames[int.Parse(args[3]) - 1].Root;
                for (int i = int.Parse(args[3]) - 1; i < Math.Min(int.Parse(args[4]), frames.Count); i++)
                {
                    var at = _body.Places(frames[i]);
                    string P(int b) => $"{at[b - 1].Z - zero.Z,4:0} {at[b - 1].X - zero.X,4:0} {at[b - 1].Y,4:0}";
                    Console.WriteLine($"{i + 1,4} pelvis {P(1)} | left foot {P(MotionBody.LeftFoot)} | right foot {P(MotionBody.RightFoot)} | left hand {P(MotionBody.LeftHand)} | right hand {P(MotionBody.RightHand)} | head {P(MotionBody.Head)} looks {MotionFacts.Looks(frames[i], _body, false) * 180 / MathF.PI:0}");
                }
                return 0;
            }
            case "look":
                _folder = args[1];
                foreach (var name in args.Skip(2))
                    Say(name, Found(Clip(name)));
                return 0;
            case "sheet":
            {
                _folder = args[1];
                var l = Named(args[3]);
                int from = int.Parse(args[4]), to = Math.Min(int.Parse(args[5]), l.Clip.Frames.Count), every = int.Parse(args[6]);
                Sheet(args[2], l, Enumerable.Range(0, (to - from) / every + 1).Select(i => (float)(from + i * every)).ToList(), args.ElementAtOrDefault(7) == "front");
                return 0;
            }
            case "make":
                _folder = args[1];
                Directory.CreateDirectory(args[2]);
                foreach (var (key, make) in Recipes.All.Where(r => args.Length == 3 || args.Skip(3).Contains(r.Key)))
                {
                    var clip = make(new Maker(_body, Clip));
                    File.WriteAllBytes(Path.Combine(args[2], key + ".emc"), clip.Write());
                    Say(key, Found(clip));
                }
                return 0;
            default:
                Console.WriteLine("facts | look | sheet | make — see Program.cs");
                return 1;
        }
    }

    private static LoadedMotion Named(string name)
    {
        if (name.StartsWith("kit:", StringComparison.Ordinal))
            return MotionEdits.OfKit(name[4..], _body);
        return Found(name.StartsWith("made:", StringComparison.Ordinal) ? Recipes.All.First(r => r.Key == name[5..]).Make(new Maker(_body, Clip)) : Clip(name));
    }

    private static LoadedMotion Found(MotionClip clip)
    {
        var m = new OwnMotion { Name = "x" };
        MotionFacts.Find(m, clip, _body);
        return new LoadedMotion(m, clip);
    }

    /// <summary>A file fitted to the game's body, all of it.</summary>
    private static MotionClip Clip(string name)
    {
        if (Fitted.TryGetValue(name, out var known))
            return known;
        if (name.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            return Fitted[name] = MotionFit.Fit(Written(name), _body);
        return Fitted[name] = MotionFit.Fit(Source(name), _body);
    }

    /// <summary>A movement that lies beside this program, as numbers: fps, the names of the joints, who hangs on whom, the rest and the frames (x y z in cm, a turn x y z w for each joint).</summary>
    private static SourceMotion Written(string name)
    {
        var path = File.Exists(name) ? name : Path.Combine(AppContext.BaseDirectory, name);
        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(path));
        var root = doc.RootElement;
        static Matrix4x4 Of(System.Text.Json.JsonElement j) => Matrix4x4.CreateFromQuaternion(Quaternion.Normalize(new Quaternion(j[3].GetSingle(), j[4].GetSingle(), j[5].GetSingle(), j[6].GetSingle()))) *
            Matrix4x4.CreateTranslation(j[0].GetSingle(), j[1].GetSingle(), j[2].GetSingle());
        return new SourceMotion
        {
            Fps = root.GetProperty("fps").GetSingle(), Action = name, Bones = root.GetProperty("names").EnumerateArray().Select(n => n.GetString()!).ToList(),
            Parents = root.GetProperty("parents").EnumerateArray().Select(n => n.GetInt32()).ToList(), Rest = root.GetProperty("rest").EnumerateArray().Select(Of).ToList(),
            Frames = root.GetProperty("frames").EnumerateArray().Select(f => f.EnumerateArray().Select(Of).ToArray()).ToList(),
        };
    }

    private static (Vector3 At, Quaternion Turn)[]? _stands;

    /// <summary>
    /// The skeleton of these files folds in half at rest, so its rest is a moment of the take in which the man only stands (Male2_A1_Stand): the one in which he moves the least.
    /// </summary>
    private static SourceMotion Source(string name)
    {
        var bvh = Bvh.Read(Path.Combine(_folder, $"Male2_{name}.bvh"));
        if (_stands == null)
        {
            var f = Bvh.Read(Path.Combine(_folder, "Male2_A1_Stand.bvh")).Frames;
            float Moves(int i) => f[i].Zip(f[i + 1], (a, b) => Vector3.Distance(a.At, b.At)).Max();
            _stands = f[Enumerable.Range(5, f.Count - 11).MinBy(i => Enumerable.Range(i - 4, 9).Sum(Moves))];
        }
        Matrix4x4 Of((Vector3 At, Quaternion Turn) j) => Matrix4x4.CreateFromQuaternion(j.Turn) * Matrix4x4.CreateTranslation(j.At);
        return new SourceMotion
        {
            Fps = bvh.Fps, Action = name, Bones = bvh.Names, Parents = Enumerable.Range(0, bvh.Names.Count).Select(bvh.Parent).ToList(), Rest = _stands.Select(Of).ToList(),
            Frames = bvh.Frames.Select(f => f.Select(Of).ToArray()).ToList(),
        };
    }

    private static void Say(string name, LoadedMotion l)
    {
        var (m, clip) = (l.Motion, l.Clip);
        var cut = MotionCut.Of(clip, m, _body);
        float hips = cut.Frames.Min(f => f.Root.Y);
        var end = cut.Frames[^1].Root;
        string blows = string.Join("; ", cut.Strikes.Select(s =>
            $"{OwnMotion.Limbs.First(x => x.Bone == s.Bone).Title} {s.From + m.First}–{s.To + m.First} at {s.Moment + m.First:0} ({s.Moment / cut.Fps:0.00} s) reach {s.Reach:0} high {s.High:0}, he went {cut.Frames[(int)s.Moment].Root.Z:0}"));
        Console.WriteLine(FormattableString.Invariant(
            $"{name,-26} {clip.Frames.Count,4} frames at {clip.Fps:0}; {m.First}–{m.Last} ×{m.Rate:0.##} = {(m.Last - m.First) / cut.Fps:0.00} s; hips down to {hips:0}, ends at {end.X:0} {end.Z:0} turned {cut.Turn * 180 / MathF.PI:0}°; {blows}"));
    }

    /// <summary>Frames side by side, eight in a row, seen from his side (or from before him), the camera going with him.</summary>
    private static void Sheet(string file, LoadedMotion l, List<float> frames, bool front)
    {
        const int w = 260, h = 300, inRow = 8;
        int rows = (frames.Count + inRow - 1) / inRow;
        var all = new byte[w * Math.Min(inRow, frames.Count) * h * rows * 4];
        int wide = w * Math.Min(inRow, frames.Count);
        float looks = MotionFacts.Looks(l.Clip.Frames[Math.Max(0, (int)frames[0] - 1)], _body, l.Motion.Lies);
        for (int i = 0; i < frames.Count; i++)
        {
            var one = new byte[w * h * 4];
            float at = Math.Clamp(frames[i] - 1, 0, l.Clip.Frames.Count - 1);
            var root = l.Clip.At(at).Root;
            MotionPicture.Draw(one, w, h, l.Clip, _body, at, l.Motion, new MotionCamera(looks + (front ? 0.35f : MathF.PI / 2 - 0.5f), 0.22f, root with { Y = 92 }, h / 235f));
            for (int y = 0; y < h; y++)
                Array.Copy(one, y * w * 4, all, ((i / inRow * h + y) * wide + i % inRow * w) * 4, w * 4);
        }
        File.WriteAllBytes(file, TextureExport.EncodePng(all, wide, h * rows));
        Console.WriteLine($"{file}: {frames.Count} frames, {string.Join(" ", frames.Select(f => f.ToString("0", CultureInfo.InvariantCulture)))}");
    }
}
