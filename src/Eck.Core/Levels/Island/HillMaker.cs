using System.Buffers.Binary;
using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Formats.Rfc;
using Eck.Core.Models;

namespace Eck.Core.Levels.Island;

/// <summary>
/// The hill over a cellar (0.9.79, the user's point 89: «Там где данж на острове багов много, подпрыгиваю наверх. … В каких то местах прям застреваю в воздухе»). The rooms of a crypt of the game stand on the level
/// of the fields, so a hill has to go over them, and one walks about on it. Till 0.9.78 it was a roof of turf that followed the rooms: with pits down to nothing where there is no room between the others, with
/// the stones of the doorways standing out of it - one was stopped by them in the middle of a meadow - and with an eave over the way in, low enough for a head.
/// <para>
/// Now it is one hill: whatever lies between the rooms is under it too, its turf comes out of the land round it and lies higher than any stone below. Before the door it hangs over the top of the wall, and the
/// arch of the door stands out of it.
/// It is a node of its own that melts away over whoever is below it (<see cref="OpenLevels"/>, <c>eck_open.c</c>); from inside there is a ceiling (<see cref="Ceiling"/>), which stays, and earth behind the holes of
/// the walls.
/// </para>
/// </summary>
public static class HillMaker
{
    /// <summary>How high the walls of the halls are, and the stones of their doorways [VERIFIED: asked of the running game from above, place by place, 25.12.2026].</summary>
    public const float WallTop = 320, ArchTop = 405;
    /// <summary>The ceiling under it: right on the walls. Whoever is higher stands on the hill.</summary>
    public const float Ceiling = 322;

    /// <summary>Squares of the turf, cm, and how many of them to a cell.</summary>
    private const int Step = 50, PerCell = (int)RfcGridChunk.CellSize / Step;
    /// <summary>The wall outside: how thick it is with the turf that hangs over it, how high.</summary>
    private const float Face = 80, FaceTop = 270;
    /// <summary>The arch of a door: so far behind the border it begins, half its breadth.</summary>
    private const float ArchBack = 30, ArchHalf = 101;
    /// <summary>So far from the walls the turf has gone under the land for good.</summary>
    private const float Reach = 350;
    /// <summary>Turf at the border of the rooms, over their walls; in the middle of the smallest of them, over the stones of its doors.</summary>
    private const float AtWall = 338, OverDoors = ArchTop + 20;

    private const string Soil = "ub6wlint01";
    private const uint Casts = 0x10000;

    /// <summary>The cells of a cellar and those among them that belong to nobody: a hill has no pits. One that has it on three sides is in it.</summary>
    public static HashSet<(int Column, int Row)> Filled(IEnumerable<(int Column, int Row)> cells)
    {
        var all = cells.ToHashSet();
        for (bool more = true; more;)
        {
            var next = all.SelectMany(c => Enumerable.Range(0, 4).Select(side => RoomGrid.Neighbour(c.Column, c.Row, side))).Where(c => !all.Contains(c)).GroupBy(c => c).Where(g => g.Count() >= 3).Select(g => g.Key).ToList();
            more = next.Count > 0;
            all.UnionWith(next);
        }
        return all;
    }

    /// <summary>
    /// The hill and its ceiling. <paramref name="doors"/> — the ways in, on the border of a cell, and which way they look; <paramref name="land"/> — how high the ground lies at a place; <paramref name="corner"/> — of a
    /// cell, in the level; <paramref name="places"/> — open cells close by, the best first: in one of them the middle of the hill's points has to lie, for the street is shown from everywhere
    /// (<see cref="RoofMaker.LeanOut"/>).
    /// </summary>
    public static (IReadOnlyList<RfcNode> Nodes, List<RfcMaterial> Materials) Make(GameData game, string name, IReadOnlyCollection<(int Column, int Row)> cells, IReadOnlyList<(Vector3 At, Vector3 Out)> doors,
        Func<float, float, float> land, Func<int, int, Vector3> corner, IEnumerable<Vector3> places, RoofStyle style, Random random)
    {
        var under = Filled(cells);
        int c0 = under.Min(c => c.Column) - 1, r0 = under.Min(c => c.Row) - 1, columns = under.Max(c => c.Column) - c0 + 2, rows = under.Max(c => c.Row) - r0 + 2, w = columns * PerCell, h = rows * PerCell;
        var origin = corner(c0, r0);
        const float cell = RfcGridChunk.CellSize;
        // the squares of the cells, from the corner of the hill's own field
        var inside = under.Select(c => new Vector2((c.Column - c0) * cell, (c.Row - r0) * cell)).ToArray();
        var outside = (from r in Enumerable.Range(0, rows) from c in Enumerable.Range(0, columns) where !under.Contains((c + c0, r + r0)) select new Vector2(c * cell, r * cell)).ToArray();
        static Vector2 Off(Vector2 p, Vector2 square) => new(MathF.Max(MathF.Max(square.X - p.X, p.X - square.X - cell), 0), MathF.Max(MathF.Max(square.Y - p.Y, p.Y - square.Y - cell), 0));
        float seedX = random.NextSingle() * 5600, seedZ = random.NextSingle() * 5600;

        var (at, ring, kept) = (new Vector3[(w + 1) * (h + 1)], new float[(w + 1) * (h + 1)], new bool[(w + 1) * (h + 1)]);
        Parallel.For(0, h + 1, gz =>
        {
            for (int gx = 0; gx <= w; gx++)
            {
                var p = new Vector2(gx * Step, gz * Step);
                var near = inside.Select(s => Off(p, s)).MinBy(o => o.LengthSquared());
                float away = near.Length(), deep = away > 0 ? 0 : outside.Min(s => Off(p, s).Length()), across = MathF.Max(near.X, near.Y);
                // the second row of squares outside ends with the wall that stands there
                if (MathF.Abs(across - 2 * Step) < 1)
                    foreach (var s in inside.Where(s => MathF.Abs(MathF.Max(Off(p, s).X, Off(p, s).Y) - 2 * Step) < 1))
                    {
                        var off = Off(p, s);
                        if (off.X > 2 * Step - 1)
                            p.X = s.X > p.X ? s.X - Face : s.X + cell + Face;
                        if (off.Y > 2 * Step - 1)
                            p.Y = s.Y > p.Y ? s.Y - Face : s.Y + cell + Face;
                    }
                float x = origin.X + p.X, z = origin.Z + p.Y;
                foreach (var (door, way) in doors)
                {
                    var off = new Vector3(x, 0, z) - door with { Y = 0 };
                    float before = Vector3.Dot(off, way), aside = (off - way * before).Length();
                    if (before is < -1 or > 2 * Step + 1 || aside > ArchHalf)
                        continue;
                    // before an arch the turf ends behind its stones
                    (x, z, away, deep) = (x - way.X * (before + ArchBack), z - way.Z * (before + ArchBack), 0, ArchBack);
                }
                float ground = land(x, z), up;
                int i = gz * (w + 1) + gx;
                if (away <= 0)
                {
                    up = AtWall + 118 * (1 - MathF.Exp(-deep / 210)) + 45 * IslandLevel.Smooth(300, 1500, deep) + style.Swell * IslandLevel.Rough(x + seedX, z + seedZ, 900, 131) * IslandLevel.Smooth(250, 700, deep)
                        + 10 * IslandLevel.Rough(x + seedX, z + seedZ, 260, 132) * IslandLevel.Smooth(60, 400, deep);
                    up = MathF.Max(up, AtWall + (OverDoors - AtWall) * MathF.Min(1, deep / 300));
                }
                else
                {
                    // out of the land where that lies high enough, and under it farther on; where it does not, the turf hangs over the top of the wall
                    float high = IslandLevel.Smooth(FaceTop - 20, FaceTop + 15, ground), bank = ground + (AtWall - ground) * (1 - IslandLevel.Smooth(0, 250, away)) - 45 * IslandLevel.Smooth(200, Reach, away);
                    up = IslandLevel.Lerp(across <= 1 ? AtWall : across <= Step + 1 ? AtWall - 22 : across <= 2 * Step + 1 ? FaceTop - 8 : ground - 45, bank, high);
                    kept[i] = high > 0;
                }
                at[i] = new Vector3(x, up, z);
                ring[i] = across;
            }
        });

        var model = new SourceModel();
        model.Materials.Add(new SourceMaterial { Name = style.Material });
        var points = new Dictionary<int, int>();
        int Point(int i)
        {
            if (!points.TryGetValue(i, out int n))
            {
                points[i] = n = model.Positions.Count;
                model.Positions.Add(at[i]);
                // (the picture is bent by noise: its repeats make no rows)
                float x = at[i].X, z = at[i].Z;
                model.Uvs.Add(new Vector2((x * 0.92f + z * 0.39f) / style.Size + 0.55f * IslandLevel.Rough(x + seedX, z, 1100, 133), (x * 0.39f - z * 0.92f) / style.Size + 0.55f * IslandLevel.Rough(x, z + seedZ, 1100, 134)));
            }
            return n;
        }
        bool Has(int x, int z)
        {
            if (x < 0 || z < 0 || x >= w || z >= h)
                return false;
            int i = z * (w + 1) + x;
            Span<int> four = [i, i + 1, i + w + 1, i + w + 2];
            bool wall = true, turf = true;
            foreach (int k in four)
                (wall, turf) = (wall && ring[k] <= 2 * Step + 1, turf && ring[k] <= Reach && (ring[k] <= 2 * Step + 1 || kept[k]));
            return wall || turf;
        }
        void Edge(int i, int j)
        {
            // where the turf ends in the open it is as thick as down to the top of the wall; under the land nobody sees its edge
            var (a, b) = (at[i], at[j]);
            if (a.Y < land(a.X, a.Z) + 3 && b.Y < land(b.X, b.Z) + 3)
                return;
            SourceCorner V(Vector3 p)
            {
                model.Positions.Add(p);
                model.Uvs.Add(new Vector2(p.X + p.Z, p.Y) / style.Size);
                return new SourceCorner(model.Positions.Count - 1, model.Uvs.Count - 1, -1);
            }
            var (p, q, u, v) = (V(a), V(a with { Y = FaceTop - 8 }), V(b with { Y = FaceTop - 8 }), V(b));
            model.Triangles.Add(new SourceTriangle(p, q, u, 0));
            model.Triangles.Add(new SourceTriangle(p, u, v, 0));
        }
        for (int z = 0; z < h; z++)
            for (int x = 0; x < w; x++)
            {
                if (!Has(x, z))
                    continue;
                int i = z * (w + 1) + x, j = i + 1, k = i + w + 1, l = k + 1;
                SourceCorner C(int n) => Point(n) is var m ? new SourceCorner(m, m, -1) : default;
                // the fold along the flatter of the two ways across
                if (MathF.Abs(at[i].Y - at[l].Y) <= MathF.Abs(at[j].Y - at[k].Y))
                {
                    model.Triangles.Add(new SourceTriangle(C(i), C(k), C(l), 0));
                    model.Triangles.Add(new SourceTriangle(C(i), C(l), C(j), 0));
                }
                else
                {
                    model.Triangles.Add(new SourceTriangle(C(i), C(k), C(j), 0));
                    model.Triangles.Add(new SourceTriangle(C(j), C(k), C(l), 0));
                }
                if (!Has(x, z - 1))
                    Edge(j, i);
                if (!Has(x - 1, z))
                    Edge(i, k);
                if (!Has(x, z + 1))
                    Edge(k, l);
                if (!Has(x + 1, z))
                    Edge(l, j);
            }
        int turfed = model.Triangles.Count;
        // the turf at a place, between the corners of its square; not where the land covers it, nor near a door
        float? Turf(float x, float z)
        {
            int gx = (int)MathF.Floor((x - origin.X) / Step), gz = (int)MathF.Floor((z - origin.Z) / Step), i = gz * (w + 1) + gx;
            if (!Has(gx, gz) || ring[i] > Step || ring[i + w + 2] > Step || doors.Any(d => Vector2.Distance(new Vector2(d.At.X, d.At.Z), new Vector2(x, z)) < 520))
                return null;
            float fx = (x - origin.X) / Step - gx, fz = (z - origin.Z) / Step - gz;
            return IslandLevel.Lerp(IslandLevel.Lerp(at[i].Y, at[i + 1].Y, fx), IslandLevel.Lerp(at[i + w + 1].Y, at[i + w + 2].Y, fx), fz);
        }
        var greens = new HillGreens(game, new Random(random.Next()));
        var field = (new Vector2(origin.X, origin.Z), new Vector2(origin.X + w * Step, origin.Z + h * Step));
        greens.LayStones(model, Turf, field);
        var records = greens.Records;
        foreach (var (stone, home) in new[] { (Soil, (string?)null), (style.Boards.Material, style.Boards.Home) })
            if (RoofMaker.Record(game, stone, home) is { } record)
                records[stone] = record;
        if (style.Own != null)
            records[style.Material] = style.Own;
        // each hangs on the street by a triangle under the ground, far on the other side of it
        RfcNode Node(SourceModel of, string called, float smooth, uint marks)
        {
            RoofMaker.LeanOut(of, places.First(p => RoofMaker.LeanOf(of, p) is var t && land(t.X, t.Z) > RoofMaker.LeanDepth + 40));
            var made = GameModel.Build(of, called, of.Materials.Select(m => (m.Name, records.GetValueOrDefault(m.Name))).ToList(), new GameModelOptions(Solid: false, SmoothAngle: smooth)).Nodes.First(n => n.Mesh != null);
            made.Flags2 |= marks;
            return made;
        }
        var node = Node(model, name, 50, RoofMaker.Fades | GameModel.Collides);
        // The light of the day lies on it as on the land: the game knows what stops it by clouds of points, and by them where one can walk. (The black over the walls of the halls stopped it till 0.9.78, up to 4.5 m,
        // and laid a dark band on the turf along every one of them: the module leaves it out here, eck_hill.c)
        var cloud = new List<Vector3>();
        for (int z = 0; z < h; z++)
            for (int x = 0; x < w; x++)
                if (Has(x, z))
                    foreach (var (fx, fz) in new[] { (0.25f, 0.25f), (0.75f, 0.25f), (0.25f, 0.75f), (0.75f, 0.75f) })
                    {
                        int i = z * (w + 1) + x;
                        var p = Vector3.Lerp(Vector3.Lerp(at[i], at[i + 1], fx), Vector3.Lerp(at[i + w + 1], at[i + w + 2], fx), fz);
                        if (p.Y > land(p.X, p.Z) - 20)
                            cloud.Add(p - new Vector3(0, 12, 0));
                    }
        var bytes = new byte[8 + cloud.Count * 12];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, 40);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4), (uint)cloud.Count);
        for (int i = 0; i < cloud.Count; i++)
            for (int k = 0; k < 3; k++)
                BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(8 + i * 12 + k * 4), cloud[i][k]);
        node.SubChunks.Add(new RfcRawChunk(GameModel.ShadePoints, bytes));
        var plants = Node(greens.Grow(Turf, field), name + "b", 50, RoofMaker.Fades);

        // beside the rooms the hill is seen from below through the holes of old walls: earth, or one would look into the sky there
        var soil = new SourceModel();
        soil.Materials.Add(new SourceMaterial { Name = Soil });
        float earth = GameMaterials.Of(Soil)?.Size ?? GameMaterials.DefaultSize;
        foreach (var t in model.Triangles.Take(turfed))
        {
            var (a, b, c) = (model.Positions[t.A.Position], model.Positions[t.B.Position], model.Positions[t.C.Position]);
            var middle = (a + b + c) / 3 - origin;
            if (cells.Contains(((int)MathF.Floor(middle.X / cell) + c0, (int)MathF.Floor(middle.Z / cell) + r0)))
                continue;
            SourceCorner V(Vector3 p)
            {
                soil.Positions.Add(p with { Y = p.Y - 4 });
                soil.Uvs.Add(new Vector2(p.X, p.Z) / earth);
                return new SourceCorner(soil.Positions.Count - 1, soil.Uvs.Count - 1, -1);
            }
            soil.Triangles.Add(new SourceTriangle(V(a), V(c), V(b), 0));
        }
        var below = Node(soil, "Soil" + name[4..], 50, 0);
        // (no shadow of it on the land, when the hill has melted away)
        below.Flags2 &= ~Casts;

        // from inside: boards or stones over the rooms, and a border down to the tops of the walls: a low sun does not look in under it. From above nobody sees them - they look down only -, but the sun does not come
        // through them into the dark when the hill has melted away [SEEN: a crypt in full sunlight without them, 24.12.2026]
        model = new SourceModel();
        model.Materials.Add(new SourceMaterial { Name = style.Boards.Material });
        void Four(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Func<Vector3, Vector2> uv)
        {
            SourceCorner V(Vector3 p)
            {
                model.Positions.Add(p);
                model.Uvs.Add(uv(p) / style.Boards.Size);
                return new SourceCorner(model.Positions.Count - 1, model.Uvs.Count - 1, -1);
            }
            var (p, q, u, v) = (V(a), V(b), V(c), V(d));
            model.Triangles.Add(new SourceTriangle(p, q, u, 0));
            model.Triangles.Add(new SourceTriangle(p, u, v, 0));
        }
        const float low = 236;
        var own = cells.ToHashSet();
        foreach (var (c, r) in cells)
        {
            var lo = corner(c, r) with { Y = Ceiling };
            var (p, q, u, v) = (lo, lo + new Vector3(cell, 0, 0), lo + new Vector3(cell, 0, cell), lo + new Vector3(0, 0, cell));
            Four(p, q, u, v, a => new Vector2(a.X, a.Z));
            foreach (var (side, a, b) in new[] { (0, p, q), (1, v, p), (2, u, v), (3, q, u) })
                if (!own.Contains(RoomGrid.Neighbour(c, r, side)))
                    Four(a, a with { Y = low }, b with { Y = low }, b, t => new Vector2(t.X + t.Z, t.Y));
        }
        var lid = GameModel.Build(model, "Lid" + name[4..], [(style.Boards.Material, records.GetValueOrDefault(style.Boards.Material))], new GameModelOptions(Solid: false, SmoothAngle: 24)).Nodes.First(n => n.Mesh != null);
        RoofMaker.Outside(lid, places.First());
        return ([node, plants, below, lid], [.. records.Values]);
    }
}
