using System.Buffers.Binary;
using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Diagnostics;
using Eck.Core.Formats.Rfc;

namespace Eck.Core.Levels;

/// <summary>
/// Doorways that lead into the black (0.9.57). The one doorway of the wall set GEWS_UWA02 was made for the menu's scene, where nobody goes through it: a black
/// sheet stands right behind the wall, over the whole of it (the other 29 sets have none). In a level built of the set — the kit's start room is — the hero
/// steps into the black and is lost there. In the copies of the game the sheet begins above the opening; it is the kit's edit of the set, the installed game
/// stays as it is.
/// </summary>
public static class DoorwayPieces
{
    private const string Package = "Resource.rpk", Black = "_black";

    /// <summary>The wall sets a build needs with open doorways: one more file of the game for each; says what was changed.</summary>
    public static List<string> Open(GameData game, List<BuiltLevel> built)
    {
        var said = new List<string>();
        var sets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var b in built)
            // the menu's scene is made for the sheet
            if (b.IsLevel && !b.Target.Entry.Equals("menuscene.rfc", StringComparison.OrdinalIgnoreCase) && RfcReader.Parse(b.Data).Grid is { } grid)
                foreach (var d in Doorways.All(grid))
                    if ((grid.Sets[d.Row * grid.Width + d.Column] & 0xF) is var set && set < grid.WallSets.Count)
                        sets.Add(grid.WallSets[(int)set].Text);
        foreach (var set in sets.Order(StringComparer.OrdinalIgnoreCase))
        {
            var target = new AssetPath(Package, set.ToLowerInvariant() + ".rfc");
            int at = built.FindIndex(b => b.Target.Equals(target));
            byte[] data;
            if (at >= 0)
                data = built[at].Data;
            else if (game.FindEntry(target) != null)
                data = game.Read(target);
            else
                continue;
            var file = RfcReader.Parse(data);
            int opened = Mend(file);
            if (opened == 0)
                continue;
            data = RfcWriter.Write(file);
            if (at >= 0)
                built[at] = built[at] with { Data = data };
            else
                built.Add(new BuiltLevel("проём", target, data, 0) { Title = $"Проёмы стен {set} открыты" });
            said.Add($"Проёмы стен {set}: чёрный лист за ними поднят над проёмом");
            Log.Info("level", $"{target}: открыто проёмов — {opened}");
        }
        return said;
    }

    /// <summary>Lifts the black sheets of a set's doorways above their openings; how many doorways were shut by one.</summary>
    public static int Mend(RfcFile set)
    {
        var nodes = set.Nodes.ToList();
        var places = ModelNode.Of(set);
        if (places.Length != nodes.Count)
            return 0;
        int opened = 0;
        for (int i = 0; i < nodes.Count; i++)
        {
            if (nodes[i].Parent != 0 || !nodes[i].Name.Text.StartsWith("+WD", StringComparison.OrdinalIgnoreCase))
                continue;
            var middle = places[i].Place.Translation;
            var parts = Enumerable.Range(0, nodes.Count).Where(k => nodes[k].Mesh?.PositionStream != null && Top(nodes, k) == i).ToList();
            bool Shut(float height, bool black) => parts.Any(k => Hits(nodes[k].Mesh!, places[k].Place, middle, height, black).Any());
            // walls and rubble in the opening are the artist's own: only a doorway that nothing but the sheet shuts is opened
            if (!Shut(120, black: true) || Shut(120, black: false))
                continue;
            float top = 120;
            while (top < 600 && !Shut(top + 5, black: false))
                top += 5;
            foreach (int k in parts)
                if (Hits(nodes[k].Mesh!, places[k].Place, middle, 120, black: true).ToList() is { Count: > 0 } sheet)
                    Lift(nodes[k].Mesh!, places[k].Place, sheet, middle.Y + top);
            opened++;
        }
        return opened;
    }

    private static int Top(List<RfcNode> nodes, int node)
    {
        for (int guard = 0; nodes[node].Parent != 0 && guard < 64; guard++)
            node = (int)nodes[node].Parent - 1;
        return node;
    }

    private static int[] Corners(RfcMesh mesh, int triangle)
    {
        var list = mesh.List(mesh.PositionStream!.ListId);
        return [.. Enumerable.Range(0, 3).Select(k => mesh.Triangles[triangle * 3 + k]).Select(v => list != null ? list.Indices[v] : v)];
    }

    /// <summary>The triangles that a line through the middle of the doorway, at a height above its floor, goes through.</summary>
    private static IEnumerable<int> Hits(RfcMesh mesh, Matrix4x4 place, Vector3 middle, float height, bool black)
    {
        var from = middle + new Vector3(0, height, 400);
        foreach (var g in mesh.Groups.Where(g => g.Material.Text.Equals(Black, StringComparison.OrdinalIgnoreCase) == black && !g.Material.Text.StartsWith("_null", StringComparison.OrdinalIgnoreCase)))
            for (int t = g.FirstTriangle; t <= g.LastTriangle; t++)
            {
                var c = Corners(mesh, t);
                var a = Vector3.Transform(mesh.PositionStream!.Vec3(c[0]), place);
                Vector3 e = Vector3.Transform(mesh.PositionStream.Vec3(c[1]), place) - a, f = Vector3.Transform(mesh.PositionStream.Vec3(c[2]), place) - a;
                // the line runs along −z
                float det = e.X * f.Y - e.Y * f.X;
                if (MathF.Abs(det) < 1e-4f)
                    continue;
                float px = from.X - a.X, py = from.Y - a.Y, u = (px * f.Y - py * f.X) / det, v = (e.X * py - e.Y * px) / det;
                float z = a.Z + u * e.Z + v * f.Z;
                if (u >= 0 && v >= 0 && u + v <= 1 && z < from.Z && z > middle.Z - 400)
                    yield return t;
            }
    }

    private static void Lift(RfcMesh mesh, Matrix4x4 place, List<int> triangles, float to)
    {
        if (!Matrix4x4.Invert(place, out var back))
            return;
        var stream = mesh.PositionStream!;
        foreach (int v in triangles.SelectMany(t => Corners(mesh, t)).Distinct())
        {
            var p = Vector3.Transform(stream.Vec3(v), place);
            if (p.Y >= to)
                continue;
            p = Vector3.Transform(p with { Y = to }, back);
            var at = stream.Data.AsSpan(v * 12);
            BinaryPrimitives.WriteSingleLittleEndian(at, p.X);
            BinaryPrimitives.WriteSingleLittleEndian(at[4..], p.Y);
            BinaryPrimitives.WriteSingleLittleEndian(at[8..], p.Z);
        }
    }
}
