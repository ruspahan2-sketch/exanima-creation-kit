using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Formats.Rfc;
using Eck.Core.Models;

namespace Eck.Core.Levels.Island;

/// <summary>What a roof is made of and how it stands.</summary>
/// <param name="Material">A material of the game (<see cref="GameMaterials"/>), taken from the user's own copy.</param>
/// <param name="Eave">How high its edge lies: over the walls.</param>
/// <param name="Slope">Metres up for a metre inwards.</param>
/// <param name="Most">So much over the edge it stays level: a large house is no tower.</param>
/// <param name="Sag">So much an old roof has sunk here and there, cm.</param>
public sealed record RoofStyle(string Material, float Eave, float Slope = 0.62f, float Most = 330, float Sag = 9, float Thick = 16)
{
    /// <summary>The model that carries the material, when <see cref="GameMaterials"/> does not know it.</summary>
    public string? Home { get; init; }
    /// <summary>Centimetres one repeat of its picture takes; 0 — as the game's own models have it.</summary>
    public float Size { get; init; }
    /// <summary>A material made for it, when none of the game's fits.</summary>
    public RfcMaterial? Own { get; init; }
    /// <summary>Rocks and hollows of a hilltop, cm.</summary>
    public float Swell { get; init; }
    /// <summary>One can stand on it.</summary>
    public bool Solid { get; init; }
    /// <summary>The height of the ceiling under it, cm; 0 — a little under the eave.</summary>
    public float Ceiling { get; init; }
    /// <summary>What the ceiling is made of, and the model that carries it.</summary>
    public (string Material, string? Home, float Size) Boards { get; init; } = ("wodpl02", null, 270);
    /// <summary>Towers that rise out of it and go with it.</summary>
    public IReadOnlyList<Turret> Turrets { get; init; } = [];
}

/// <summary>A square tower: its middle in cells, half its width, how high its walls and its cap reach, cm.</summary>
public sealed record Turret(float Column, float Row, float Half, float Wall, float Cap);

/// <summary>
/// Roofs of houses built of the pieces of a grid (0.9.75, the user's point 59). The game has houses with roofs under its open sky; the roof melts away when the player is under it (FUN_100090710, «RoofFade»
/// in the game's own files) — by the box round it, which for a crooked house covers half a street. So the roof of a house made here is a node of its own that the kit's module takes away by the cells of the
/// house (<see cref="OpenLevels"/>, <c>eck_open.c</c>). From below, for the views out of the eyes, it has a ceiling of boards.
/// <para>Its shape: over every place it is as high as that place is far from the nearest edge, counted along the axes — for walls that all go along them it is the roof a carpenter would build: hips on the
/// corners, valleys in the nooks, one ridge along the middle.</para>
/// </summary>
public static class RoofMaker
{
    /// <summary>Squares of a roof, cm; the edge of a house lies on them.</summary>
    private const int Step = 50;
    private const int PerCell = (int)RfcGridChunk.CellSize / Step;
    /// <summary>From the border of a cell: the wall outside is 75 cm thick, the roof goes 25 on.</summary>
    private const int Over = 100 / Step;
    /// <summary>When it fades it goes wholly (+0x22C = 1), not to a half.</summary>
    public const uint Fades = 0x08000000;

    /// <summary>
    /// The roof over some cells. <paramref name="beside"/> — cells of other houses: there the roof ends at the border. <paramref name="outside"/> — the middle of the bounds is put there (an open cell close
    /// by): the game gives a mesh to the room the middle of its bounds is in and draws it only with that room (FUN_100148280), and a roof belongs to the open.
    /// </summary>
    /// <returns>
    /// The roof and, where one can stand on it (a hilltop over a cellar), its lid: the ceiling as a node of its own that never goes. From above nobody sees it - it looks down only - but the sun does not come
    /// through it into the dark when the roof has melted away [SEEN: a crypt in full sunlight without it, 24.12.2026].
    /// </returns>
    public static (RfcNode Node, RfcNode? Lid, List<RfcMaterial> Materials) Make(GameData game, string name, IReadOnlyCollection<(int Column, int Row)> cells, Func<int, int, bool> beside, Func<int, int, Vector3> corner,
        Vector3 outside, RoofStyle style, Random random)
    {
        int c0 = cells.Min(c => c.Column) - 1, r0 = cells.Min(c => c.Row) - 1, w = (cells.Max(c => c.Column) - c0 + 2) * PerCell, h = (cells.Max(c => c.Row) - r0 + 2) * PerCell;
        var own = cells.ToHashSet();
        var covered = new bool[w * h];
        for (int z = 0; z < h; z++)
            for (int x = 0; x < w; x++)
            {
                var cell = (x / PerCell + c0, z / PerCell + r0);
                if (own.Contains(cell))
                    covered[z * w + x] = true;
                else if (!beside(cell.Item1, cell.Item2))
                    for (int j = -Over; j <= Over && !covered[z * w + x]; j++)
                        for (int i = -Over; i <= Over; i++)
                            if (x + i >= 0 && z + j >= 0 && own.Contains(((x + i) / PerCell + c0, (z + j) / PerCell + r0)))
                            {
                                covered[z * w + x] = true;
                                break;
                            }
            }
        // how many squares it is to the edge, along the axes and the diagonals alike
        var far = new int[w * h];
        int Far(int x, int z) => x < 0 || z < 0 || x >= w || z >= h ? 0 : far[z * w + x];
        for (int i = 0; i < far.Length; i++)
            if (covered[i])
                far[i] = Math.Min(Math.Min(Far(i % w - 1, i / w), Far(i % w - 1, i / w - 1)), Math.Min(Far(i % w, i / w - 1), Far(i % w + 1, i / w - 1))) + 1;
        for (int i = far.Length - 1; i >= 0; i--)
            if (covered[i])
                far[i] = Math.Min(far[i], Math.Min(Math.Min(Far(i % w + 1, i / w), Far(i % w + 1, i / w + 1)), Math.Min(Far(i % w, i / w + 1), Far(i % w - 1, i / w + 1))) + 1);
        int At(int x, int z)
        {
            int best = int.MaxValue;
            for (int j = -1; j <= 0; j++)
                for (int i = -1; i <= 0; i++)
                    best = Math.Min(best, Far(x + i, z + j));
            return best;
        }
        var origin = corner(c0, r0);
        // the sinking of an old roof: a slow wave of its own for every house
        float a = random.NextSingle() * 6.28f, b = random.NextSingle() * 6.28f, c = random.NextSingle() * 6.28f;
        float Height(int x, int z)
        {
            int d = At(x, z);
            float up = MathF.Min(d * Step * style.Slope, style.Most);
            float px = x * Step / 100f, pz = z * Step / 100f, inward = MathF.Min(1, d / 5f);
            float wave = MathF.Sin(px * 1.15f + a) * MathF.Sin(pz * 0.93f + b) * 0.6f + MathF.Sin(px * 2.3f + pz * 1.7f + c) * 0.4f;
            if (style.Swell > 0)
            {
                // a hilltop: no waves and no ridges, only a rise from its edge and what noise makes
                float qx = px * 100 + a * 900, qz = pz * 100 + b * 900, wide = 0;
                for (int j = -9; j <= 9; j += 3)
                    for (int i = -9; i <= 9; i += 3)
                        wide += At(Math.Clamp(x + i, 0, w), Math.Clamp(z + j, 0, h)) / 49f;
                float rise = style.Most * (1 - MathF.Exp(-wide * Step * style.Slope / style.Most)), hold = Math.Clamp((d - 2) / 6f, 0, 1);
                // (its rim goes under the land round it, a metre before the wall it comes out)
                return style.Eave + (d switch { 0 => -36, 1 => 4, _ => 20 }) + hold * (rise + style.Swell * IslandLevel.Rough(qx, qz, 1500, 131) + style.Sag * IslandLevel.Rough(qx, qz, 420, 132));
            }
            return style.Eave + up - style.Sag * inward * (0.5f + 0.5f * wave);
        }
        float size = style.Size > 0 ? style.Size : GameMaterials.Of(style.Material)?.Size ?? GameMaterials.DefaultSize;
        var model = new SourceModel();
        model.Materials.Add(new SourceMaterial { Name = style.Material });
        var point = new Dictionary<(int, int, bool), int>();
        int Point(int x, int z, bool low)
        {
            if (!point.TryGetValue((x, z, low), out int i))
            {
                point[(x, z, low)] = i = model.Positions.Count;
                model.Positions.Add(origin + new Vector3(x * Step, Height(x, z) - (low ? style.Thick : 0), z * Step));
            }
            return i;
        }
        float along = MathF.Sqrt(1 + style.Slope * style.Slope) * Step / size;
        var uvs = new Dictionary<Vector2, int>();
        int Uv(float u, float v)
        {
            var uv = new Vector2(u, v);
            if (!uvs.TryGetValue(uv, out int i))
            {
                uvs[uv] = i = model.Uvs.Count;
                model.Uvs.Add(uv);
            }
            return i;
        }
        void Triangle((int X, int Z) p, (int X, int Z) q, (int X, int Z) s)
        {
            // which way it goes up: the rows of slates lie across that
            int dp = At(p.X, p.Z), dq = At(q.X, q.Z), ds = At(s.X, s.Z);
            float ux = q.X - p.X, uz = q.Z - p.Z, vx = s.X - p.X, vz = s.Z - p.Z, det = ux * vz - uz * vx;
            float gx = ((dq - dp) * vz - (ds - dp) * uz) / det, gz = ((ds - dp) * ux - (dq - dp) * vx) / det;
            // (on a hilltop the picture is bent by noise: its repeats make no rows)
            SourceCorner Of((int X, int Z) t, int d) => style.Swell > 0 ? new(Point(t.X, t.Z, false), Uv((t.X * 0.92f + t.Z * 0.39f) * Step / size + 0.55f * IslandLevel.Rough(t.X * Step + a * 700, t.Z * Step, 1100, 133),
                    (t.X * 0.39f - t.Z * 0.92f) * Step / size + 0.55f * IslandLevel.Rough(t.X * Step, t.Z * Step + b * 700, 1100, 134)), -1) :
                new(Point(t.X, t.Z, false), MathF.Abs(gx) > MathF.Abs(gz) + 0.01f ? Uv((gx > 0 ? -t.Z : t.Z) * Step / size, d * along) : MathF.Abs(gz) > 0.01f ? Uv((gz > 0 ? t.X : -t.X) * Step / size, d * along)
                    : Uv(t.X * Step / size, t.Z * Step / size), -1);
            model.Triangles.Add(new SourceTriangle(Of(p, dp), Of(q, dq), Of(s, ds), 0));
        }
        for (int z = 0; z < h; z++)
            for (int x = 0; x < w; x++)
            {
                if (!covered[z * w + x])
                    continue;
                int d00 = At(x, z), d10 = At(x + 1, z), d01 = At(x, z + 1), d11 = At(x + 1, z + 1);
                // the fold goes through the corner that is unlike the others
                if (d10 + d01 == d00 + d11 ? (x + z) % 2 == 0 : d10 == d01)
                {
                    Triangle((x, z), (x, z + 1), (x + 1, z + 1));
                    Triangle((x, z), (x + 1, z + 1), (x + 1, z));
                }
                else
                {
                    Triangle((x, z), (x, z + 1), (x + 1, z));
                    Triangle((x + 1, z), (x, z + 1), (x + 1, z + 1));
                }
                // its edge
                void Edge(int nx, int nz, (int X, int Z) p, (int X, int Z) q)
                {
                    if (nx >= 0 && nz >= 0 && nx < w && nz < h && covered[nz * w + nx])
                        return;
                    float u0 = (p.X + p.Z) * Step / size, u1 = (q.X + q.Z) * Step / size, v = style.Thick / size;
                    var (pt, pl, qt, ql) = (new SourceCorner(Point(p.X, p.Z, false), Uv(u0, v), -1), new SourceCorner(Point(p.X, p.Z, true), Uv(u0, 0), -1),
                        new SourceCorner(Point(q.X, q.Z, false), Uv(u1, v), -1), new SourceCorner(Point(q.X, q.Z, true), Uv(u1, 0), -1));
                    model.Triangles.Add(new SourceTriangle(pt, pl, ql, 0));
                    model.Triangles.Add(new SourceTriangle(pt, ql, qt, 0));
                }
                Edge(x, z - 1, (x + 1, z), (x, z));
                Edge(x - 1, z, (x, z), (x, z + 1));
                Edge(x, z + 1, (x, z + 1), (x + 1, z + 1));
                Edge(x + 1, z, (x + 1, z + 1), (x + 1, z));
            }
        // from below: boards over the rooms, the underside of the eaves
        var roof = model;
        if (style.Solid)
            model = new SourceModel();
        int boards = model.Materials.Count;
        model.Materials.Add(new SourceMaterial { Name = style.Boards.Material });
        void Under(float x0, float z0, float x1, float z1, float y)
        {
            SourceCorner V(float vx, float vz)
            {
                model.Positions.Add(origin + new Vector3(vx, y, vz));
                model.Uvs.Add(new Vector2(vx, vz) / style.Boards.Size);
                return new SourceCorner(model.Positions.Count - 1, model.Uvs.Count - 1, -1);
            }
            var (p, q, u, v) = (V(x0, z0), V(x1, z0), V(x1, z1), V(x0, z1));
            model.Triangles.Add(new SourceTriangle(p, q, u, boards));
            model.Triangles.Add(new SourceTriangle(p, u, v, boards));
        }
        float over = style.Ceiling > 0 ? style.Ceiling : style.Eave - 8;
        foreach (var (cc, cr) in cells)
            Under((cc - c0) * RfcGridChunk.CellSize, (cr - r0) * RfcGridChunk.CellSize, (cc - c0 + 1) * RfcGridChunk.CellSize, (cr - r0 + 1) * RfcGridChunk.CellSize, over);
        for (int z = 0; z < h; z++)
            for (int x = 0; x < w; x++)
                if (covered[z * w + x] && !own.Contains((x / PerCell + c0, z / PerCell + r0)))
                    Under(x * Step, z * Step, (x + 1) * Step, (z + 1) * Step, style.Eave - style.Thick);
        RfcNode? lid = null;
        var more = new List<RfcMaterial>();
        if (style.Solid)
        {
            // a border down to the tops of the walls, seen from inside only: a low sun does not look in under the lid
            const float size1 = RfcGridChunk.CellSize, low = 236;
            foreach (var (cc, cr) in cells)
            {
                float x0 = (cc - c0) * size1, z0 = (cr - r0) * size1, x1 = x0 + size1, z1 = z0 + size1;
                foreach (var (nc, nr, ax, az, bx, bz) in new[] { (cc, cr - 1, x0, z0, x1, z0), (cc - 1, cr, x0, z1, x0, z0), (cc, cr + 1, x1, z1, x0, z1), (cc + 1, cr, x1, z0, x1, z1) })
                {
                    if (own.Contains((nc, nr)))
                        continue;
                    SourceCorner V(float x, float y, float z)
                    {
                        model.Positions.Add(origin + new Vector3(x, y, z));
                        model.Uvs.Add(new Vector2(x + z, y) / style.Boards.Size);
                        return new SourceCorner(model.Positions.Count - 1, model.Uvs.Count - 1, -1);
                    }
                    var (at, al, bl, bt) = (V(ax, over, az), V(ax, low, az), V(bx, low, bz), V(bx, over, bz));
                    model.Triangles.Add(new SourceTriangle(at, al, bl, boards));
                    model.Triangles.Add(new SourceTriangle(at, bl, bt, boards));
                }
            }
            (lid, more) = Finish(game, model, "Lid" + name[4..], style with { Own = null }, 24);
            Outside(lid, outside);
            model = roof;
        }
        foreach (var t in style.Turrets)
        {
            var at = corner(0, 0) + new Vector3(t.Column, 0, t.Row) * RfcGridChunk.CellSize;
            AddTower(model, t, at, style.Eave, size, random);
        }
        if (!style.Solid)
            LeanOut(model, outside);
        var (node, records) = Finish(game, model, name, style, style.Swell > 0 ? 50 : 24);
        node.Flags2 |= Fades | (style.Solid ? GameModel.Collides : 0);
        Outside(node, outside);
        return (node, lid, [.. records, .. more]);
    }

    /// <summary>How deep under the ground the triangle of <see cref="LeanOut"/> lies.</summary>
    public const float LeanDepth = -60;

    /// <summary>
    /// Moves the middle of a mesh to a place beside it. The game hangs a mesh on the room the middle of its points lies in - it reckons that itself, whatever the file says (FUN_100148280) - and shows what
    /// hangs on a room only as far as one looks into the room: a roof that hung on its house was seen through the door alone [SEEN: a town without roofs from its streets, 24.12.2026]. A triangle of a
    /// centimetre under the ground, as far on the other side as is needed, makes it the street's.
    /// </summary>
    private static void LeanOut(SourceModel model, Vector3 to)
    {
        var (min, max) = (model.Positions.Aggregate(Vector3.Min), model.Positions.Aggregate(Vector3.Max));
        static float Far(float lo, float hi, float want) => want > (lo + hi) / 2 ? 2 * want - lo : 2 * want - hi;
        var at = new Vector3(Far(min.X, max.X, to.X), LeanDepth, Far(min.Z, max.Z, to.Z));
        int n = model.Positions.Count, k = model.Uvs.Count;
        // (its points lie inwards of the place, or the middle would go past it)
        float x = at.X > to.X ? -1.5f : 1.5f, z = at.Z > to.Z ? -1.5f : 1.5f;
        model.Positions.AddRange([at, at + new Vector3(x, 0, 0), at + new Vector3(0, 0, z)]);
        model.Uvs.AddRange([Vector2.Zero, new Vector2(0.01f, 0), new Vector2(0, 0.01f)]);
        SourceCorner C(int i) => new(n + i, k + i, -1);
        model.Triangles.Add(x * z > 0 ? new SourceTriangle(C(0), C(2), C(1), 0) : new SourceTriangle(C(0), C(1), C(2), 0));
    }

    private const string Stone = "wallstnmsb2", StoneHome = "gews_stnmsb.rfc";

    private static (RfcNode Node, List<RfcMaterial> Records) Finish(GameData game, SourceModel model, string name, RoofStyle style, float smooth)
    {
        var used = model.Materials.Select(m => (m.Name, Record: m.Name == style.Material && style.Own != null ? style.Own : Record(game, m.Name, m.Name == Stone ? StoneHome : m.Name == style.Material ? style.Home : m.Name == style.Boards.Material ? style.Boards.Home : null))).ToList();
        var node = GameModel.Build(model, name, used, new GameModelOptions(Solid: false, SmoothAngle: smooth)).Nodes.First(n => n.Mesh != null);
        return (node, used.Select(u => u.Record).OfType<RfcMaterial>().ToList());
    }

    /// <summary>A tower of the wall of a town: the stones of its shaft over those of the grid, a cap of slates. It melts away while it stands between the player and the camera.</summary>
    public static (RfcNode Node, List<RfcMaterial> Materials) MakeTower(GameData game, string name, Turret tower, Vector3 middle, float from, Vector3 outside, RoofStyle style, Random random)
    {
        var model = new SourceModel();
        model.Materials.Add(new SourceMaterial { Name = style.Material });
        AddTower(model, tower, middle, from, style.Size > 0 ? style.Size : GameMaterials.Of(style.Material)?.Size ?? GameMaterials.DefaultSize, random);
        var (node, records) = Finish(game, model, name, style, 24);
        node.Flags2 |= Fades;
        Outside(node, outside);
        return (node, records);
    }

    /// <summary>
    /// The middle of the bounds goes to an open cell close by, the bounds grow to hold the mesh from there: the game gives a mesh to the room that place is in and draws it only with that room
    /// (FUN_100148280), and a roof belongs to the street. The module puts the true ones back when the level is there.
    /// </summary>
    private static void Outside(RfcNode node, Vector3 outside)
    {
        var (min, max) = (node.BoundsCenter - node.BoundsHalf, node.BoundsCenter + node.BoundsHalf);
        node.BoundsCenter = outside with { Y = node.BoundsCenter.Y };
        node.BoundsHalf = Vector3.Max(max - node.BoundsCenter, node.BoundsCenter - min);
        node.Radius = node.BoundsHalf.Length();
    }

    private static void AddTower(SourceModel model, Turret t, Vector3 at, float from, float size, Random random)
    {
        int stone = model.Materials.FindIndex(m => m.Name == Stone);
        if (stone < 0)
        {
            stone = model.Materials.Count;
            model.Materials.Add(new SourceMaterial { Name = Stone });
        }
        SourceCorner V(Vector3 p, Vector2 uv)
        {
            model.Positions.Add(p);
            model.Uvs.Add(uv);
            return new SourceCorner(model.Positions.Count - 1, model.Uvs.Count - 1, -1);
        }
        void Quad(int material, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector2 ua, Vector2 ub, Vector2 uc, Vector2 ud)
        {
            var (i, j, k, l) = (V(a, ua), V(b, ub), V(c, uc), V(d, ud));
            model.Triangles.Add(new SourceTriangle(i, j, k, material));
            if (Vector3.DistanceSquared(a, d) > 1)
                model.Triangles.Add(new SourceTriangle(i, k, l, material));
        }
        // The picture of the wall is a scan, not one that repeats: pieces of wall on black. Its one even stretch is laid over every face, and where a face is higher than it, once more the other way up.
        const float u0 = 0.118f, u1 = 0.958f, v0 = 0.472f, v1 = 0.828f, wideToHigh = (u1 - u0) / (v1 - v0);
        // the four faces: outward, then to the right of whoever looks at it from outside
        int face = 0;
        foreach (var (n, r) in new[] { (Vector3.UnitZ, Vector3.UnitX), (Vector3.UnitX, -Vector3.UnitZ), (-Vector3.UnitZ, -Vector3.UnitX), (-Vector3.UnitX, Vector3.UnitZ) })
        {
            float high = t.Half * 2 / wideToHigh;
            bool mirror = face++ % 2 == 1;
            float Lean(float y) => t.Half - 14 * (y - from) / Math.Max(1, t.Wall - from);
            float U(float x) => u0 + (u1 - u0) * ((mirror ? -x : x) * 0.5f + 0.5f);
            void Band(float y0, float y1, float h0, float h1, float va, float vb)
            {
                Vector3 P(float x, float y, float h) => at with { Y = y } + n * h + r * (x * h);
                Quad(stone, P(-1, y1, h1), P(-1, y0, h0), P(1, y0, h0), P(1, y1, h1), new Vector2(U(-1), vb), new Vector2(U(-1), va), new Vector2(U(1), va), new Vector2(U(1), vb));
            }
            for (int k = 0; from + k * high < t.Wall - 1; k++)
            {
                float y0 = from + k * high, y1 = MathF.Min(t.Wall, y0 + high), part = (y1 - y0) / high;
                Band(y0, y1, Lean(y0), Lean(y1), k % 2 == 0 ? v0 : v1, k % 2 == 0 ? v0 + (v1 - v0) * part : v1 - (v1 - v0) * part);
            }
            // a course that stands out under the cap
            float top = t.Wall, wide = Lean(top) + 26;
            Band(top - 34, top - 8, Lean(top), wide, v0 + 0.2f, v0 + 0.23f);
            Band(top - 8, top + 12, wide, wide, v0 + 0.23f, v0 + 0.25f);
            // (the underside of the cap, for the eyes of a passer-by)
            if (n == Vector3.UnitZ)
            {
                float e = wide + 24;
                Vector3 B(float x, float z) => at with { Y = top + 4 } + new Vector3(x * e, 0, z * e);
                Quad(stone, B(-1, -1), B(1, -1), B(1, 1), B(-1, 1), new Vector2(u0, v0), new Vector2(u1, v0), new Vector2(u1, v1), new Vector2(u0, v1));
            }
            // the cap: four sides up to a point, its rows of slates level; the eave goes out a little
            const int steps = 6;
            float eave = wide + 24;
            for (int k = 0; k < steps; k++)
            {
                float a = k / (float)steps, b = (k + 1) / (float)steps;
                // a little steeper towards the top
                float Up(float s) => top + 4 + t.Cap * (0.82f * s + 0.18f * s * s);
                float ha = eave * (1 - a), hb = eave * (1 - b), slant = MathF.Sqrt(eave * eave + t.Cap * t.Cap);
                Vector3 P(float x, float y, float h) => at with { Y = y } + n * h + r * (x * h);
                Quad(0, P(-1, Up(b), hb), P(-1, Up(a), ha), P(1, Up(a), ha), P(1, Up(b), hb), new Vector2(-hb, slant * b) / size, new Vector2(-ha, slant * a) / size, new Vector2(ha, slant * a) / size, new Vector2(hb, slant * b) / size);
            }
        }
    }

    /// <summary>The record of a material that the game's libraries have not: from the model that carries it.</summary>
    public static RfcMaterial? Record(GameData game, string name, string? home = null)
    {
        if (game.FindMaterial(name, null).Material != null)
            return null;
        home ??= GameMaterials.Of(name)?.Home ?? throw new ArgumentException($"Материала «{name}» нет в игре");
        var file = game.ReadModel(home.EndsWith(".rfc", StringComparison.OrdinalIgnoreCase) ? new AssetPath("Resource.rpk", home) : new AssetPath("Objlib.rpk", home));
        return file.FindMaterial(name) ?? throw new InvalidDataException($"В «{home}» нет материала «{name}»");
    }
}
