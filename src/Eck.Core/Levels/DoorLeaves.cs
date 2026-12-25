using System.Numerics;
using Eck.Core.Formats.Rfc;
using Eck.Core.Physics;

namespace Eck.Core.Levels;

/// <summary>
/// A leaf of a door, a gate or a trap: the node of the model that turns on its hinge or runs on its slide, and how far
/// (0.9.50). It comes from the links of the leaf's body (<see cref="PhysicsBody.Links"/>), whose support points are in the axes
/// of the node's parent:
/// <list type="bullet">
/// <item>a hinge: a pin (two on one line — the hinge itself, one — the line stands upright) and a rope from the leaf's free corner
/// to where that corner is in the model; the model has the leaf half open, so the rope lets it swing as far to both sides:
/// shut and wide open (a plain door: 96°);</item>
/// <item>a slide: the axis goes from where the model has the leaf — drawn aside, open — to where it is shut.</item>
/// </list>
/// Shut, a leaf stands square to the frame: that is where the game's levels keep the shut ones [VERIFIED: data, DoorLeafTests].
/// </summary>
public sealed class DoorLeaf
{
    /// <summary>The node's name (the pose in the level goes by it) and its number in the file.</summary>
    public required string Node { get; init; }
    public required int Index { get; init; }
    /// <summary>Where the model has it, in the model's own space.</summary>
    public required Matrix4x4 Rest { get; init; }
    public required bool Slides { get; init; }
    /// <summary>A point of the hinge.</summary>
    public required Vector3 Pivot { get; init; }
    /// <summary>The hinge's line (a unit), or the way of the slide from open to shut (cm).</summary>
    public required Vector3 Axis { get; init; }
    /// <summary>From <see cref="Rest"/>: the turn round the hinge (radians) or the share of the slide's way, shut and wide open.</summary>
    public required float Shut { get; init; }
    public required float Wide { get; init; }
    /// <summary>The corner the hinge's rope holds (the leaf's own axes) — the end of a lever's handle; null — no rope.</summary>
    public Vector3? Corner { get; init; }
    /// <summary>How far the rope lets it turn each way from <see cref="Rest"/> (radians, below and above 0).</summary>
    public (float Back, float Ahead) Reach { get; init; }

    /// <summary>How far it goes from shut to wide open: degrees, or centimetres of a slide.</summary>
    public float Travel => Slides ? Axis.Length() : MathF.Abs(Wide - Shut) * 180 / MathF.PI;

    /// <summary>Where it is, in the model's space: 0 — shut, 1 — wide open.</summary>
    public Matrix4x4 At(float opening)
    {
        float t = Shut + (Wide - Shut) * Math.Clamp(opening, 0, 1);
        return Slides ? Rest * Matrix4x4.CreateTranslation(Axis * t) : Turned(t);
    }

    /// <summary>Where it is turned by an angle (radians) round its hinge from where the model has it.</summary>
    public Matrix4x4 Turned(float angle) =>
        Rest * Matrix4x4.CreateTranslation(-Pivot) * Matrix4x4.CreateFromAxisAngle(Axis, angle) * Matrix4x4.CreateTranslation(Pivot);

    /// <summary>How open it is where it stands at <paramref name="place"/> (the model's space); a little below 0 or above 1 when past its ends.</summary>
    public float Opening(Matrix4x4 place)
    {
        float t;
        if (Slides)
            t = Vector3.Dot(place.Translation - Rest.Translation, Axis) / Axis.LengthSquared();
        else
        {
            // the turn between the leaf's own axes, the one the hinge turns most
            var across = Across(Rest);
            t = Turn(across.Of(Rest), across.Of(place));
            // the ends lie within half a turn of the middle: the same turn counted the other way round is not meant
            float middle = (Shut + Wide) / 2;
            while (t - middle > MathF.PI) t -= 2 * MathF.PI;
            while (t - middle < -MathF.PI) t += 2 * MathF.PI;
        }
        return Wide == Shut ? 0 : (t - Shut) / (Wide - Shut);
    }

    private (int Row, Func<Matrix4x4, Vector3> Of) Across(Matrix4x4 m)
    {
        var rows = new Func<Matrix4x4, Vector3>[] { x => new(x.M11, x.M12, x.M13), x => new(x.M21, x.M22, x.M23), x => new(x.M31, x.M32, x.M33) };
        int best = Enumerable.Range(0, 3).MinBy(k => MathF.Abs(Vector3.Dot(rows[k](m), Axis)));
        return (best, rows[best]);
    }

    /// <summary>The signed angle from one direction to another round the hinge.</summary>
    private float Turn(Vector3 from, Vector3 to) => Turn(from, to, Axis);

    private static float Turn(Vector3 from, Vector3 to, Vector3 axis)
    {
        from -= Vector3.Dot(from, axis) * axis;
        to -= Vector3.Dot(to, axis) * axis;
        return MathF.Atan2(Vector3.Dot(Vector3.Cross(from, to), axis), Vector3.Dot(from, to));
    }

    /// <summary>The leaves of a door's model (empty — nothing in it moves).</summary>
    public static List<DoorLeaf> Of(RfcFile model)
    {
        var leaves = new List<DoorLeaf>();
        var nodes = ModelNode.Of(model);
        var files = model.Nodes.ToList();
        var bodies = new PhysicsBody?[nodes.Length];
        for (int i = 0; i < nodes.Length; i++)
        {
            if (files[i].SubChunks.FirstOrDefault(c => c.Type == PhysicsBody.ChunkType) is not { } chunk)
                continue;
            try
            {
                bodies[i] = PhysicsBody.Parse(chunk.Data);
            }
            catch (IO.EckFormatException)
            {
                // a body that does not read moves nothing here (none in the game's files)
            }
        }
        for (int i = 0; i < nodes.Length; i++)
            if (bodies[i] is { Links.Count: > 0 } body && !OnAnother(i) && Leaf(nodes, i, body) is { } leaf)
                leaves.Add(leaf);
        return leaves;

        // a knocker hangs on the leaf: it goes with it
        bool OnAnother(int i)
        {
            for (int p = nodes[i].Parent, depth = 0; p >= 0 && depth < 64; p = nodes[p].Parent, depth++)
                if (bodies[p] is { Links.Count: > 0 })
                    return true;
            return false;
        }
    }

    private static DoorLeaf? Leaf(ModelNode[] nodes, int i, PhysicsBody body)
    {
        var rest = nodes[i].Place;
        // the support's points: in the parent's axes, from where the node is
        var support = nodes[i].Parent >= 0 ? nodes[nodes[i].Parent].Place : Matrix4x4.Identity;
        support.Translation = rest.Translation;
        if (body.Links.FirstOrDefault(l => l.Slides) is { Axis: { } way } && way.LengthSquared() > 1)
            return new DoorLeaf { Node = nodes[i].Name, Index = i, Rest = rest, Slides = true, Pivot = rest.Translation, Axis = Vector3.TransformNormal(way, support), Shut = 1, Wide = 0 };

        var pins = body.Links.Where(l => l.IsPin).Select(l => Vector3.Transform(l.B, support)).ToList();
        if (pins.Count == 0)
            return null;
        var axis = pins.Count > 1 && Vector3.Distance(pins[0], pins[^1]) > 1 ? Vector3.Normalize(pins[^1] - pins[0]) : Vector3.UnitY;
        // one way round for every door: up, or along +Z, +X
        if (axis.Y < -0.5f || (MathF.Abs(axis.Y) <= 0.5f && axis.X + axis.Z < 0))
            axis = -axis;
        var pivot = pins[0];
        // shut — square to the frame: the leaf's own X along the object's, whichever way is nearer
        var x = new Vector3(rest.M11, rest.M12, rest.M13);
        float ahead = Turn(x, Vector3.UnitX, axis), behind = Turn(x, -Vector3.UnitX, axis);
        float shut = MathF.Abs(ahead) <= MathF.Abs(behind) ? ahead : behind;
        // the rope of the free corner: as far as it lets the leaf go each way from where the model has it
        var ropes = body.Links.Where(l => l.IsRope).Select(l => (Corner: Vector3.Transform(l.A, rest), Hold: Vector3.Transform(l.B, support), l.MaxDistance)).ToList();
        float Reach(int side)
        {
            const float step = MathF.PI / 720;
            for (int k = 1; k <= 720; k++)
            {
                var turn = Matrix4x4.CreateTranslation(-pivot) * Matrix4x4.CreateFromAxisAngle(axis, side * k * step) * Matrix4x4.CreateTranslation(pivot);
                if (ropes.Any(r => Vector3.Distance(Vector3.Transform(r.Corner, turn), r.Hold) > r.MaxDistance + 0.05f))
                    return side * (k - 1) * step;
            }
            return side * MathF.PI;
        }
        int away = shut > 0 ? -1 : 1;
        float wide = ropes.Count > 0 ? Reach(away) : shut + away * MathF.PI / 2;
        if (ropes.Count > 0 && MathF.Abs(shut) < 0.02f && MathF.Abs(Reach(-away)) > MathF.Abs(wide))
            wide = Reach(-away); // a model that has the leaf shut: to the side it opens
        return new DoorLeaf
        {
            Node = nodes[i].Name, Index = i, Rest = rest, Slides = false, Pivot = pivot, Axis = axis, Shut = shut, Wide = wide,
            Corner = body.Links.FirstOrDefault(l => l.IsRope)?.A, Reach = ropes.Count > 0 ? (Reach(-1), Reach(1)) : default,
        };
    }

    /// <summary>
    /// The poses of a door's leaves standing at <paramref name="instance"/> (a level's sub-chunks): each leaf as open as
    /// <paramref name="opening"/> says for it (null — left as it is), with what hangs on it. The other sub-chunks stay.
    /// </summary>
    public static List<RfcRawChunk> Pose(RfcFile model, Matrix4x4 instance, IEnumerable<RfcRawChunk> chunks, Func<DoorLeaf, float?> opening)
    {
        var result = chunks.ToList();
        var nodes = ModelNode.Of(model);
        var hanging = model.Nodes.Select(n => n.SubChunks.Any(c => c.Type == PhysicsBody.ChunkType)).ToArray();
        foreach (var leaf in Of(model))
        {
            if (opening(leaf) is not { } share)
                continue;
            Put(leaf, leaf.At(share) * instance);
        }
        return result;

        void Put(DoorLeaf leaf, Matrix4x4 place)
        {
            int at = result.FindIndex(c => c.Type == TestFacilityLevel.PoseChunk && NodePose.Read([c]) is [var p] && string.Equals(p.Node, leaf.Node, StringComparison.OrdinalIgnoreCase));
            if (at >= 0)
            {
                // what hangs on it (a knocker as it swung) keeps its place on the leaf
                var now = NodePose.Read([result[at]])[0];
                if (!NodePose.Same(now.Place, place))
                    result[at] = TestFacilityLevel.MovePoses([result[at]], LevelDocument.Delta(now.Place, place))[0];
                return;
            }
            result.Add(new NodePose(leaf.Node, 0, place, On(leaf.Index)).Write());

            List<NodePose> On(int parent) =>
                Enumerable.Range(0, nodes.Length).Where(k => nodes[k].Parent == parent && hanging[k])
                    .Select(k => new NodePose(nodes[k].Name, 0, nodes[k].Place * LevelDocument.Delta(leaf.Rest, place), On(k))).ToList();
        }
    }

    /// <summary>How open the leaves of a door stand in a level: by their poses, a leaf without one — as in the model.</summary>
    public static List<(DoorLeaf Leaf, float Opening)> Read(RfcFile model, Matrix4x4 instance, IEnumerable<RfcRawChunk> chunks)
    {
        var poses = NodePose.Read(chunks);
        Matrix4x4.Invert(instance, out var back);
        return Of(model).Select(leaf => (leaf, leaf.Opening(poses.FirstOrDefault(p => string.Equals(p.Node, leaf.Node, StringComparison.OrdinalIgnoreCase)) is { } pose
            ? pose.Place * back
            : leaf.Rest))).ToList();
    }
}

/// <summary>
/// The handle of a lever (0.9.50): a hinge whose rope lets it go to two ends, up and down; the model has it in between, so a lever
/// without a pose settles by itself. In the game's levels the handles of levers that have not signalled yet are up — of those whose
/// ends are swapped (flag 0x1) down [VERIFIED: data, 58 levers, DoorLeafTests].
/// </summary>
public static class LeverHandle
{
    /// <summary>The handle and its two ends (radians from where the model has it); null — the model has none.</summary>
    public static (DoorLeaf Handle, float Up, float Down)? Of(RfcFile model)
    {
        if (DoorLeaf.Of(model).FirstOrDefault(l => !l.Slides && l.Corner != null && l.Reach.Ahead - l.Reach.Back > 0.2f) is not { } handle)
            return null;
        float Height(float angle) => Vector3.Transform(handle.Corner!.Value, handle.Turned(angle)).Y;
        var (back, ahead) = handle.Reach;
        return MathF.Abs(Height(back) - Height(ahead)) < 5 ? null : Height(back) > Height(ahead) ? (handle, back, ahead) : (handle, ahead, back);
    }

    /// <summary>Which end the handle of a lever in a level is nearer to; null — no pose of it (or no handle).</summary>
    public static bool? IsUp(RfcFile model, Matrix4x4 instance, IEnumerable<RfcRawChunk> chunks) => IsUp(Of(model), instance, chunks);

    /// <param name="of">What <see cref="Of"/> says of the model.</param>
    public static bool? IsUp((DoorLeaf Handle, float Up, float Down)? of, Matrix4x4 instance, IEnumerable<RfcRawChunk> chunks)
    {
        if (of is not var (handle, up, down) ||
            NodePose.Read(chunks).FirstOrDefault(p => string.Equals(p.Node, handle.Node, StringComparison.OrdinalIgnoreCase)) is not { } pose || !Matrix4x4.Invert(instance, out var back))
            return null;
        float Tip(Matrix4x4 m) => Vector3.Transform(handle.Corner!.Value, m).Y;
        float now = Tip(pose.Place * back);
        return MathF.Abs(now - Tip(handle.Turned(up))) < MathF.Abs(now - Tip(handle.Turned(down)));
    }

    /// <summary>The sub-chunks of a lever with its handle at one of its ends; the others stay.</summary>
    public static List<RfcRawChunk> Pose(RfcFile model, Matrix4x4 instance, IEnumerable<RfcRawChunk> chunks, bool up)
    {
        var result = chunks.ToList();
        if (Of(model) is not var (handle, high, low))
            return result;
        var pose = new NodePose(handle.Node, 0, handle.Turned(up ? high : low) * instance, []).Write();
        int at = result.FindIndex(c => c.Type == TestFacilityLevel.PoseChunk && NodePose.Read([c]) is [var p] && string.Equals(p.Node, handle.Node, StringComparison.OrdinalIgnoreCase));
        if (at >= 0)
            result[at] = pose;
        else
            result.Add(pose);
        return result;
    }
}
