using System.Buffers.Binary;
using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Formats.Rfc;
using Eck.Core.IO;
using Eck.Core.Models;

namespace Eck.Core.Levels.Island;

/// <summary>
/// A wall of a level as one sees it who stands in the middle of its cell and looks straight at it: the pieces of its own cell and of the one behind it, whichever is in front. In the game the space between two walls is
/// filled with black plates; where one of them shows, the wall has a hole.
/// </summary>
public sealed class WallLook
{
    private const float Step = 5, Wide = 300, High = 320;
    private const int Columns = (int)(Wide / Step), Rows = (int)(High / Step);

    /// <summary>A dark place of a wall: a rectangle round it (cm, from the middle of the wall and from the floor), how far from the middle of the cell it begins (less than 0), how many places of five by five
    /// centimetres it has, and whether the dark is a plate of the cell behind.</summary>
    public readonly record struct Dark(float Left, float Right, float Bottom, float Top, float Deep, int Dots, bool Behind)
    {
        public float Broad => Right - Left;
        public float Tall => Top - Bottom;
        /// <summary>As large as a window of the game's walls, and as high over the floor.</summary>
        public bool Window => Broad is >= 45 and <= 135 && Tall is >= 90 and <= 170 && Bottom is >= 60 and <= 130;
    }

    private readonly record struct Face(Vector3 A, Vector3 B, Vector3 C, bool Dark);

    private readonly LevelGridBuilder _grid;
    private readonly Dictionary<(int Column, int Row), List<GridMesh>> _cells;
    private readonly Dictionary<string, List<RfcNode>> _nodes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(string, int), List<Face>> _faces = [];

    public WallLook(GameData game, RfcGridChunk grid)
    {
        var sets = new Dictionary<string, RfcFile?>(StringComparer.OrdinalIgnoreCase);
        _grid = new LevelGridBuilder(grid, name =>
        {
            if (!sets.TryGetValue(name, out var file))
            {
                var path = new AssetPath("Resource.rpk", name + ".rfc");
                sets[name] = file = game.FindEntry(path) == null ? null : game.ReadModel(path);
            }
            return file;
        }).Build();
        foreach (var (name, file) in sets)
            if (file != null)
                _nodes[name] = file.Nodes.ToList();
        _cells = _grid.Meshes.Where(m => m.Kind is not (GridPieceKind.Floor or GridPieceKind.Ceiling)).GroupBy(m => (m.Column, m.Row)).ToDictionary(g => g.Key, g => g.ToList());
    }

    private List<Face> FacesOf(string set, int node)
    {
        if (_faces.TryGetValue((set, node), out var list))
            return list;
        list = [];
        if (_nodes.TryGetValue(set, out var nodes) && nodes[node].Mesh is { PositionStream: { } stream, HasTriangles: true } mesh)
        {
            var at = mesh.List(stream.ListId)?.Indices;
            Vector3 P(int t)
            {
                int v = mesh.Triangles[t];
                return stream.Vec3(at?[v] ?? v);
            }
            foreach (var g in mesh.Groups)
            {
                bool dark = g.Material.Text.StartsWith("_black", StringComparison.OrdinalIgnoreCase);
                // (what is not drawn hides nothing)
                if (!dark && g.Material.Text is ['_', ..])
                    continue;
                for (int t = g.FirstTriangle * 3; t < g.LastTriangle * 3 + 3; t += 3)
                    list.Add(new Face(P(t), P(t + 1), P(t + 2), dark));
            }
        }
        return _faces[(set, node)] = list;
    }

    /// <summary>What is seen at every place of a wall: how far, and whose; depth is <see cref="float.MinValue"/> where there is nothing.</summary>
    private (float[] Depth, bool[] Black, bool[] Behind) See(int column, int row, int side)
    {
        var (depth, black, behind) = (new float[Columns * Rows], new bool[Columns * Rows], new bool[Columns * Rows]);
        Array.Fill(depth, float.MinValue);
        Matrix4x4.Invert(LevelGridBuilder.SideRotation(side, _grid.CellCentre(row, column)), out var back);
        var (nc, nr) = RoomGrid.Neighbour(column, row, side);
        foreach (var (cell, theirs) in new[] { ((column, row), false), ((nc, nr), true) })
        {
            if (!_cells.TryGetValue(cell, out var meshes))
                continue;
            foreach (var m in meshes)
            {
                var place = m.World * back;
                foreach (var f in FacesOf(m.Set, m.Node))
                {
                    var (a, b, c) = (Vector3.Transform(f.A, place), Vector3.Transform(f.B, place), Vector3.Transform(f.C, place));
                    // (a face is seen from its front only)
                    float area = (b.X - a.X) * (c.Y - a.Y) - (c.X - a.X) * (b.Y - a.Y);
                    if (area < 1e-2f)
                        continue;
                    int x0 = Math.Max(0, (int)((MathF.Min(a.X, MathF.Min(b.X, c.X)) + Wide / 2) / Step - 1)), x1 = Math.Min(Columns - 1, (int)((MathF.Max(a.X, MathF.Max(b.X, c.X)) + Wide / 2) / Step + 1));
                    int y0 = Math.Max(0, (int)(MathF.Min(a.Y, MathF.Min(b.Y, c.Y)) / Step - 1)), y1 = Math.Min(Rows - 1, (int)(MathF.Max(a.Y, MathF.Max(b.Y, c.Y)) / Step + 1));
                    for (int y = y0; y <= y1; y++)
                        for (int x = x0; x <= x1; x++)
                        {
                            float px = (x + 0.5f) * Step - Wide / 2, py = (y + 0.5f) * Step;
                            float u = ((b.X - px) * (c.Y - py) - (c.X - px) * (b.Y - py)) / area, v = ((c.X - px) * (a.Y - py) - (a.X - px) * (c.Y - py)) / area, w = 1 - u - v;
                            if (u < 0 || v < 0 || w < 0)
                                continue;
                            float z = a.Z * u + b.Z * v + c.Z * w;
                            int i = y * Columns + x;
                            // (what stands in the room itself is not the wall)
                            if (z < -100 && z > depth[i])
                                (depth[i], black[i], behind[i]) = (z, f.Dark, theirs);
                        }
                }
            }
        }
        return (depth, black, behind);
    }

    /// <summary>The dark places of a wall, those of a few dots left out.</summary>
    public List<Dark> DarkOf(int column, int row, int side)
    {
        var (depth, black, behind) = See(column, row, side);
        bool Open(int i) => black[i] || depth[i] == float.MinValue;
        var list = new List<Dark>();
        var seen = new bool[depth.Length];
        var ahead = new Stack<int>();
        for (int s = 0; s < seen.Length; s++)
        {
            if (seen[s] || !Open(s))
                continue;
            int left = Columns, right = -1, bottom = Rows, top = -1, count = 0, others = 0;
            float deep = float.MinValue;
            seen[s] = true;
            ahead.Push(s);
            while (ahead.TryPop(out int i))
            {
                int x = i % Columns, y = i / Columns;
                (left, right, bottom, top) = (Math.Min(left, x), Math.Max(right, x), Math.Min(bottom, y), Math.Max(top, y));
                count++;
                others += behind[i] ? 1 : 0;
                deep = MathF.Max(deep, depth[i]);
                foreach (int j in new[] { x > 0 ? i - 1 : -1, x < Columns - 1 ? i + 1 : -1, i - Columns, i + Columns })
                    if (j >= 0 && j < seen.Length && !seen[j] && Open(j))
                    {
                        seen[j] = true;
                        ahead.Push(j);
                    }
            }
            if (count >= 24)
                list.Add(new Dark(left * Step - Wide / 2, (right + 1) * Step - Wide / 2, bottom * Step, (top + 1) * Step, deep, count, others * 2 > count));
        }
        return list;
    }

    /// <summary>The nearest and the farthest place of a rectangle of a wall; null — part of it is no wall.</summary>
    public (float Near, float Far)? Surface(int column, int row, int side, float left, float right, float bottom, float top)
    {
        var (depth, black, _) = See(column, row, side);
        var (near, far) = (float.MinValue, float.MaxValue);
        for (int y = Math.Max(0, (int)(bottom / Step)); y < Math.Min(Rows, MathF.Ceiling(top / Step)); y++)
            for (int x = Math.Max(0, (int)((left + Wide / 2) / Step)); x < Math.Min(Columns, MathF.Ceiling((right + Wide / 2) / Step)); x++)
            {
                int i = y * Columns + x;
                if (black[i] || depth[i] == float.MinValue)
                    return null;
                (near, far) = (MathF.Max(near, depth[i]), MathF.Min(far, depth[i]));
            }
        return near == float.MinValue ? null : (near, far);
    }
}

/// <summary>
/// The windows of the houses (0.9.76, the user's point 75). In the walls of the game a window is a hole with a black plate behind it: its levels lie under the ground or in the night. On the island, by day, that was a black
/// hole in a house and in a room. A pane goes into it: a frame with a lattice from the game's own sheet of windows; from a room the day is seen in it, from the street the glass is dark.
/// </summary>
public static class WindowMaker
{
    private const string Glass = "windowlit a1", GlassHome = "gews_tsa01.rfc";
    /// <summary>The panes one sees the day through, and those that are dark.</summary>
    public const string Day = "eckpane day", Dim = "eckpane dim";

    /// <summary>The windows of the sheet, dots of its 1024: with their frames.</summary>
    private static readonly (float X0, float Y0, float X1, float Y1)[] Lattices = [(12, 14, 265, 414), (440, 14, 632, 414), (532, 434, 782, 702), (172, 546, 362, 756)];
    private static readonly (float X0, float Y0, float X1, float Y1)[] Lozenges = [(652, 16, 866, 414), (798, 444, 1010, 700), (174, 770, 318, 1014), (750, 738, 1008, 1004)];
    /// <summary>A plank of a frame, for the sides.</summary>
    private static readonly (float X0, float Y0, float X1, float Y1) Plank = (12, 24, 28, 404);

    /// <summary>The two materials: the game's window with as much light in its panes as is asked.</summary>
    public static List<RfcMaterial> Materials(GameData game)
    {
        var from = RoofMaker.Record(game, Glass, GlassHome) ?? game.FindMaterial(Glass, null).Material!;
        RfcMaterial With(string name, float light)
        {
            var record = (byte[])from.Record.Clone();
            for (int k = 0; k < 3; k++)
                BinaryPrimitives.WriteSingleLittleEndian(record.AsSpan(4 * k), BitConverter.ToSingle(from.Record, 4 * k) * light);
            return new RfcMaterial(Name16.From(name), record);
        }
        return [With(Day, 0.38f), With(Dim, 0.06f)];
    }

    /// <summary>
    /// A pane as a node of the level. <paramref name="place"/> — the middle of the cell it is seen from, turned to its wall (<see cref="LevelGridBuilder.SideRotation"/>); the rectangle is that of the hole, the frame
    /// goes a little beyond it; <paramref name="deep"/> — where the glass is, less than 0; <paramref name="thick"/> — how far the sides of the frame go back.
    /// </summary>
    public static RfcNode Make(string name, Matrix4x4 place, float left, float right, float bottom, float top, float deep, float thick, bool day, bool lozenges, IReadOnlyList<RfcMaterial> materials)
    {
        const float over = 4, sheet = 1024;
        (left, right, bottom, top) = (left - over, right + over, bottom - over, top + over);
        float ratio = (right - left) / (top - bottom);
        var w = (lozenges ? Lozenges : Lattices).MinBy(l => MathF.Abs(MathF.Log((l.X1 - l.X0) / (l.Y1 - l.Y0) / ratio)));
        string glass = day ? Day : Dim;
        var model = new SourceModel();
        model.Materials.Add(new SourceMaterial { Name = glass });
        // a face, its corners against the clock for whoever looks at it, from the lower left one
        void Face(Vector3 a, Vector3 b, Vector3 c, Vector3 d, (float X0, float Y0, float X1, float Y1) of)
        {
            int n = model.Positions.Count;
            foreach (var p in new[] { a, b, c, d })
                model.Positions.Add(Vector3.Transform(p, place));
            // (a picture is counted from its bottom, the rows of the sheet from the top)
            model.Uvs.AddRange([new Vector2(of.X0, sheet - of.Y1) / sheet, new Vector2(of.X1, sheet - of.Y1) / sheet, new Vector2(of.X1, sheet - of.Y0) / sheet, new Vector2(of.X0, sheet - of.Y0) / sheet]);
            SourceCorner C(int i) => new(n + i, n + i, -1);
            model.Triangles.Add(new SourceTriangle(C(0), C(1), C(2), 0));
            model.Triangles.Add(new SourceTriangle(C(0), C(2), C(3), 0));
        }
        Vector3 P(float x, float y, float z) => new(x, y, z);
        float rear = deep - thick;
        Face(P(left, bottom, deep), P(right, bottom, deep), P(right, top, deep), P(left, top, deep), w);
        if (thick > 0)
        {
            Face(P(left, bottom, rear), P(left, bottom, deep), P(left, top, deep), P(left, top, rear), Plank);
            Face(P(right, bottom, deep), P(right, bottom, rear), P(right, top, rear), P(right, top, deep), Plank);
            Face(P(left, top, deep), P(right, top, deep), P(right, top, rear), P(left, top, rear), Plank);
            Face(P(left, bottom, rear), P(right, bottom, rear), P(right, bottom, deep), P(left, bottom, deep), Plank);
        }
        return GameModel.Build(model, name, [(glass, materials.First(m => m.Name.Text == glass))], new GameModelOptions(Solid: false, SmoothAngle: 20)).Nodes.First(n => n.Mesh != null);
    }
}
