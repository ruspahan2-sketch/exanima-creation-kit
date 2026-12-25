using System.Numerics;
using System.Text.Json.Serialization;

namespace Eck.Core.Motions;

/// <summary>What a blow does to the one it meets besides what the blocks of the ability do (0.9.77, the user's point 76).</summary>
public enum StrikeFells
{
    /// <summary>As the kit has had it: a leg that lands on the head fells, nothing else does.</summary>
    Usual,
    /// <summary>It never does.</summary>
    Never,
    /// <summary>He reels; one who has little strength left goes down.</summary>
    Reels,
    /// <summary>Down he goes, whatever of him it has met.</summary>
    Always,
    /// <summary>His legs are swept from under him.</summary>
    Sweeps,
}

/// <summary>A blow inside a movement: with what, in which frames (from 1), how much of the strength of the blocks it has. A series of blows has several.</summary>
public sealed class MotionStrike
{
    public int Bone { get; set; }
    public int From { get; set; }
    public int To { get; set; }
    /// <summary>The frame the limb goes by before him in; 0 — the kit finds it.</summary>
    public int Moment { get; set; }
    public float Power { get; set; } = 1;
    public StrikeFells Fells { get; set; }

    public MotionStrike Clone() => (MotionStrike)MemberwiseClone();
}

/// <summary>
/// A movement of the project's own (0.9.63, the user's point 25): made in Blender or taken from Mixamo, fitted to the game's body. <c>motions/&lt;id&gt;.json</c> — its name and
/// what of it goes into the game, <c>motions/&lt;id&gt;.emc</c> — the frames (<see cref="MotionClip"/>). The block «Своё движение» of an ability or an event plays it; in the
/// game the kit's module does (<c>src/Eck.Runtime/eck_motions.c</c>).
/// </summary>
public sealed class OwnMotion
{
    public const int CurrentFormat = 1;

    /// <summary>The limbs a blow can be made with: the bone and its name.</summary>
    public static IReadOnlyList<(int Bone, string Title)> Limbs { get; } =
        [(0, "никого не бьёт"), (MotionBody.RightFoot, "правая нога"), (MotionBody.LeftFoot, "левая нога"), (MotionBody.RightHand, "правая рука"), (MotionBody.LeftHand, "левая рука")];

    public int Format { get; set; } = CurrentFormat;
    /// <summary>What the game knows it by; made when the movement is taken into a project, the same in its mods.</summary>
    public uint Id { get; set; }
    public string Name { get; set; } = "";
    /// <summary>The file it was made of, and which of its movements.</summary>
    public string Source { get; set; } = "";
    public string Action { get; set; } = "";
    /// <summary>The frames that go into the game, from 1.</summary>
    public int First { get; set; } = 1;
    public int Last { get; set; }
    /// <summary>He begins it lying: it is for one who was knocked down. Else he stands.</summary>
    public bool Lies { get; set; }
    /// <summary>The bone that strikes (<see cref="Limbs"/>) and the frames it strikes in.</summary>
    public int Strike { get; set; }
    public int StrikeFrom { get; set; }
    public int StrikeTo { get; set; }
    /// <summary>More of that blow (0.9.77): the frame it comes in (0 — the kit finds it), how much of the strength of the blocks it has, whether it fells.</summary>
    public int StrikeMoment { get; set; }
    public float StrikePower { get; set; } = 1;
    public StrikeFells StrikeFells { get; set; }
    /// <summary>The blows after the first one: a series.</summary>
    public List<MotionStrike>? More { get; set; }
    /// <summary>How fast it goes by itself, 1 — as in the file.</summary>
    public float Rate { get; set; } = 1;
    /// <summary>He lies at the end of it too: a roll.</summary>
    public bool EndsLying { get; set; }
    /// <summary>He is led to his foe by steps, also aside, not by turning: a blow with a step out of the way.</summary>
    public bool Aside { get; set; }
    /// <summary>Kicks that go high pass over him while it is played.</summary>
    public bool Evades { get; set; }

    /// <summary>All its blows, one after another.</summary>
    [JsonIgnore]
    public IReadOnlyList<MotionStrike> Strikes => Strike <= 0 ? [] :
        [new MotionStrike { Bone = Strike, From = StrikeFrom, To = StrikeTo, Moment = StrikeMoment, Power = StrikePower, Fells = StrikeFells }, .. More ?? []];

    /// <summary>Changes one of its blows (from 0; the number after the last adds one); one that strikes with nothing goes away, and the next stand in its place.</summary>
    public void SetStrike(int k, Action<MotionStrike> change)
    {
        var all = Strikes.Select(s => s.Clone()).ToList();
        if (k == all.Count)
            all.Add(new MotionStrike());
        change(all[k]);
        all.RemoveAll(s => s.Bone <= 0);
        var first = all.FirstOrDefault() ?? new MotionStrike();
        (Strike, StrikeFrom, StrikeTo, StrikeMoment, StrikePower, StrikeFells) = (first.Bone, first.From, first.To, first.Moment, first.Power, first.Fells);
        More = all.Count > 1 ? all.Skip(1).ToList() : null;
    }

    [JsonIgnore]
    public string FileName => $"{Id:x8}.json";
    [JsonIgnore]
    public string ClipName => $"{Id:x8}.emc";

    public OwnMotion Clone()
    {
        var m = (OwnMotion)MemberwiseClone();
        m.More = More?.Select(s => s.Clone()).ToList();
        return m;
    }
}

/// <summary>A blow as the game gets it: the frames count from 0 of the cut.</summary>
/// <param name="Moment">The frame the limb goes by before him in.</param>
/// <param name="Reach">How far from where he stood that is, cm.</param>
/// <param name="High">How high.</param>
public sealed record CutStrike(int Bone, int From, int To, float Moment, float Reach, float High, float Power, StrikeFells Fells);

/// <summary>What of a movement goes into the game: the chosen frames, turned so that he looks along +Z when he begins, and what the module has to know of them.</summary>
/// <param name="Turn">How much he has turned at the end, radians.</param>
public sealed record MotionCut(IReadOnlyList<MotionFrame> Frames, float Fps, bool Lies, float Turn, IReadOnlyList<CutStrike> Strikes)
{
    /// <summary>The first blow: the only one of most movements.</summary>
    public int Strike => Strikes.Count > 0 ? Strikes[0].Bone : 0;
    public int From => Strikes.Count > 0 ? Strikes[0].From : 0;
    public int To => Strikes.Count > 0 ? Strikes[0].To : 0;
    public float Moment => Strikes.Count > 0 ? Strikes[0].Moment : 0;
    public float Reach => Strikes.Count > 0 ? Strikes[0].Reach : 0;
    public float High => Strikes.Count > 0 ? Strikes[0].High : 0;

    /// <param name="mirrored">Left for right.</param>
    public static MotionCut Of(MotionClip clip, OwnMotion m, MotionBody body, bool mirrored = false)
    {
        int first = Math.Clamp(m.First, 1, clip.Frames.Count - 1) - 1, last = Math.Clamp(m.Last <= 0 ? clip.Frames.Count : m.Last, first + 2, clip.Frames.Count) - 1;
        var start = clip.Frames[first];
        var turn = MotionFit.Heading(-MotionFacts.Looks(start, body, m.Lies));
        var from = start.Root with { Y = 0 };
        var frames = clip.Frames.Skip(first).Take(last - first + 1)
            .Select(f => new MotionFrame(Vector3.Transform(f.Root - from, turn), f.Turns.Select(q => MotionFit.Then(q, turn)).ToArray())).ToList();
        if (mirrored)
            frames = frames.Select(body.Mirrored).ToList();
        var strikes = new List<CutStrike>();
        foreach (var s in m.Strikes)
        {
            int bone = mirrored ? MotionBody.Twin(s.Bone) : s.Bone, a = Math.Clamp(s.From - 1 - first, 0, frames.Count - 1), b = Math.Clamp(s.To - 1 - first, a, frames.Count - 1);
            float best = float.MinValue, moment = 0, reach = 0, high = 0;
            for (int i = s.Moment > 0 ? Math.Clamp(s.Moment - 1 - first, a, b) : a; i <= (s.Moment > 0 ? Math.Clamp(s.Moment - 1 - first, a, b) : b); i++)
            {
                var at = body.Places(frames[i])[bone - 1];
                // (as far before him as it comes, and little aside)
                if (at.Z - MathF.Abs(at.X) * 0.5f is var far && far > best)
                    (best, moment, reach, high) = (far, i, MathF.Sqrt(at.X * at.X + at.Z * at.Z), at.Y);
            }
            strikes.Add(new CutStrike(bone, a, b, moment, reach, high, s.Power, s.Fells));
        }
        var end = Vector3.Transform(Vector3.UnitZ, frames[^1].Turns[MotionBody.Head - 1]);
        float turned = MathF.Abs(end.Y) < 0.9f ? MathF.Atan2(end.X, end.Z) : 0;
        return new MotionCut(frames, clip.Fps * (m.Rate > 0 ? m.Rate : 1), m.Lies, turned, strikes);
    }
}

/// <summary>What the kit finds in a movement by itself: how it begins, what strikes, which frames are worth playing.</summary>
public static class MotionFacts
{
    /// <summary>
    /// Where he looks at a moment, radians from +Z to +X. A fighter stands half aside and looks at the one he strikes: the head tells it. Of one who lies — where his
    /// feet are.
    /// </summary>
    public static float Looks(MotionFrame f, MotionBody body, bool lies)
    {
        if (lies)
        {
            var along = f.Root - body.Places(f)[MotionBody.Head - 1];
            return MathF.Atan2(along.X, along.Z);
        }
        foreach (int bone in new[] { MotionBody.Head, MotionBody.Chest, MotionBody.Pelvis })
            if (Vector3.Transform(Vector3.UnitZ, f.Turns[bone - 1]) is var look && MathF.Abs(look.Y) < 0.85f)
                return MathF.Atan2(look.X, look.Z);
        return 0;
    }

    /// <summary>Fills a movement with what is found: <see cref="OwnMotion.Lies"/>, the frames, the limb and when it strikes.</summary>
    public static void Find(OwnMotion m, MotionClip clip, MotionBody body)
    {
        var at = clip.Frames.Select(body.Places).ToList();
        int n = at.Count;
        // cm a second, over a tenth of a second at least two frames: a file may tremble
        int step = Math.Max(1, (int)MathF.Round(clip.Fps / 40));
        float Speed(int i, int bone)
        {
            int a = Math.Max(0, i - step), b = Math.Min(n - 1, i + step);
            return Vector3.Distance(at[a][bone - 1], at[b][bone - 1]) / ((b - a) / clip.Fps);
        }
        int[] feet = [MotionBody.RightFoot, MotionBody.LeftFoot], hands = [MotionBody.RightHand, MotionBody.LeftHand];
        var up = Vector3.Transform(Vector3.UnitY, clip.Frames[0].Turns[MotionBody.Chest - 1]);
        m.Lies = clip.Frames[0].Root.Y < body.Hip * 0.45f && up.Y < 0.6f;

        // what does not move at the ends is not played: he answers sooner (hands that sway in a stance are no beginning)
        float wake = m.Lies ? 150 : 40;
        int first = Enumerable.Range(0, n).FirstOrDefault(i => feet.Append(MotionBody.Head).Any(b => Speed(i, b) > wake) || hands.Any(b => Speed(i, b) > wake * 2.5f), 0);
        first = Math.Max(0, first - (int)MathF.Round(clip.Fps * 0.03f));
        int last = Enumerable.Range(0, n).LastOrDefault(i => feet.Any(b => Speed(i, b) > 60) || Speed(i, MotionBody.Pelvis) > 40, n - 1);
        last = Math.Min(n - 1, last + (int)MathF.Round(clip.Fps * 0.03f));
        if (m.Lies)
        {
            // up again and half straight: the rest of it the game's own muscles do as smoothly, and he is his own master sooner
            float full = Math.Min(body.Hip, clip.Frames.Skip(n / 2).Max(f => f.Root.Y));
            int low = Enumerable.Range(0, n).Where(i => clip.Frames[i].Root.Y > full * 0.6f).Select(i => (int?)i).FirstOrDefault() ?? 0;
            for (int i = low; i < n; i++)
                if (clip.Frames[i].Root.Y < clip.Frames[low].Root.Y)
                    low = i;
            int stands = Enumerable.Range(low, n - low).FirstOrDefault(i => clip.Frames[i].Root.Y >= full * 0.76f && feet.All(b => at[i][b - 1].Y < 20), last);
            last = Math.Clamp(stands, first + 1, last);
        }
        if (last - first < clip.Fps * 0.2f)
            (first, last) = (0, n - 1);
        (m.First, m.Last) = (first + 1, last + 1);

        // the blow: of the hands and the feet the one that flies fast and far before him (in a turn the arms may fly faster, but not there), as long as it is about as fast
        (m.Strike, m.StrikeFrom, m.StrikeTo, m.StrikeMoment, m.More) = (0, 0, 0, 0, null);
        if (m.Lies)
            return;
        float looks = Looks(clip.Frames[first], body, false);
        var ahead = new Vector3(MathF.Sin(looks), 0, MathF.Cos(looks));
        var stood = clip.Frames[first].Root;
        var (limb, peak, when, most) = (0, 0f, 0, 0f);
        foreach (int b in feet.Concat(hands))
            for (int i = first; i <= last; i++)
                if (Speed(i, b) is var v && v > 450 && Vector3.Dot(at[i][b - 1] - stood, ahead) is var far && far > 45 && v * far > most)
                    (limb, peak, when, most) = (b, v, i, v * far);
        if (limb == 0)
            return;
        int from = when, to = when;
        while (from > first && Speed(from - 1, limb) > peak * 0.45f)
            from--;
        while (to < last && Speed(to + 1, limb) > peak * 0.45f)
            to++;
        (m.Strike, m.StrikeFrom, m.StrikeTo) = (limb, from + 1, to + 1);
    }

    /// <summary>What is found, in words: «начинает лёжа, кадры 11–91 из 122».</summary>
    public static string Say(OwnMotion m, MotionClip clip)
    {
        var parts = new List<string> { m.Lies ? "начинает лёжа" : "начинает стоя", $"кадры {m.First}–{m.Last} из {clip.Frames.Count}: {(m.Last - m.First) / clip.Fps:0.0} с" };
        if (m.Strike > 0)
            parts.Add($"бьёт {string.Join(", потом ", m.Strikes.Select(s => $"{OwnMotion.Limbs.First(l => l.Bone == s.Bone).Title}, кадры {s.From}–{s.To}"))}");
        return string.Join("; ", parts);
    }
}
