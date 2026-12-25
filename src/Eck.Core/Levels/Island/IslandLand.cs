using System.Numerics;
using Eck.Core.Formats.Rfc;
using Eck.Core.Formats.Rft;

namespace Eck.Core.Levels.Island;

/// <summary>
/// The land of the island: the line of its shore, how high it lies, what covers it. All of it is reckoned from places and a seed, a vertex by itself: the same every time, on any number of cores.
/// </summary>
public sealed partial class IslandLevel
{
    /// <summary>The level of the sea, cm: the town stands at 0, where the pieces of the grid stand.</summary>
    public const float Sea = -200;
    /// <summary>The waves of a sea run so far up a beach over its calm level (the coordinator's number, 24.12.2026).</summary>
    private const float Waves = 13;
    private const float Cell = RfcGridChunk.CellSize;

    /// <summary>The shore, cells, clockwise from the north-west, and what it is like there: 0 — a beach, 1 — a cliff.</summary>
    private static readonly (float C, float R, float Cliff)[] Shore =
    [
        // the north: cliffs, a cove with shingle behind the chapel, another under the hill of the ruins
        (7.4f, 8.8f, 1), (9.2f, 5.9f, 1), (12.4f, 4.7f, 1), (15.6f, 6, 1), (18.4f, 4.5f, 1), (21.4f, 6.1f, .9f), (24.4f, 7, .55f), (27.2f, 5.5f, .9f), (30.6f, 4.3f, 1), (33.6f, 5.3f, 1), (36.2f, 7.8f, .55f), (38.8f, 8.5f, .4f), (41.2f, 7.1f, .7f),
        (44.6f, 4.7f, 1), (48.4f, 5, 1), (51.2f, 7.8f, 1), (52.2f, 10.8f, 1), (54.2f, 13, .95f), (54.6f, 15.3f, .8f),
        // the east: a bay, the harbour behind a tongue of land, the cape of the farm
        (52.4f, 17.1f, .45f), (51.3f, 19.4f, .25f), (52.7f, 21.4f, .45f), (52.5f, 23, .3f), (50.7f, 24, .1f), (49.9f, 25.4f, 0), (49.8f, 27.4f, 0), (50, 29.4f, 0), (51.3f, 30.7f, .15f), (54.1f, 31.4f, .5f), (57.1f, 33, .9f), (56.5f, 35.6f, .8f),
        (53.7f, 37.4f, .35f), (53.1f, 39.7f, .4f), (55.3f, 42.1f, .8f), (57.5f, 44.4f, 1), (57.7f, 47.2f, .95f), (55.5f, 49.4f, .6f), (54.1f, 51.2f, .5f), (54.3f, 53.2f, .4f), (51.8f, 54.4f, .2f),
        // the south: sand, the mouth of the river, the beach he wakes on, a spit
        (49.2f, 53.8f, .1f), (46.8f, 55.4f, .05f), (44, 54.5f, 0), (40.8f, 54.8f, 0), (38.4f, 56.2f, 0), (35.6f, 55, 0), (32.2f, 55.5f, 0), (28.6f, 55.6f, 0), (25.6f, 54.2f, 0), (23, 55.6f, .05f), (20.8f, 57.8f, 0), (18.5f, 59.4f, 0), (17.1f, 59, 0),
        (18.1f, 56.6f, 0), (17.5f, 54.1f, .1f), (15.4f, 52.5f, .35f),
        // the west: low cliffs, the cape of the hamlet, the sands by the pond, the forest's shore
        (12.8f, 51.7f, .6f), (9.9f, 50, .8f), (8.7f, 47.2f, .7f), (10.5f, 44.6f, .3f), (9.6f, 42.3f, .3f), (6.5f, 41.3f, .7f), (5.3f, 38.7f, .6f), (7.4f, 36.4f, .1f), (8.8f, 34, .05f), (8.3f, 31.4f, .2f), (5.5f, 29.8f, .8f), (4.9f, 26.4f, 1), (7.1f, 23.4f, .6f),
        (8, 20.8f, .4f), (5.7f, 18.4f, .8f), (4.9f, 14.6f, 1), (6, 11.4f, 1),
    ];

    /// <summary>Islets and rocks off the shore: middle and radius in cells.</summary>
    private static readonly (float C, float R, float Radius)[] Islets =
    [
        (59.1f, 30.2f, .8f), (58.3f, 28.2f, .35f), (58.6f, 19.4f, .6f), (57.2f, 21.2f, .3f), (12.6f, 57.2f, .75f), (10.9f, 55.4f, .4f), (25.8f, 58.9f, .5f), (4.5f, 21.7f, .45f), (4.6f, 35, .4f), (59.2f, 50.6f, .6f), (57.4f, 55.5f, .75f),
        (36.6f, 4.7f, .35f), (47.4f, 58.5f, .4f),
    ];

    /// <summary>Hills: where (cells), how far, how high (cm).</summary>
    private static readonly (float C, float R, float Radius, float Height)[] Hills =
    [
        (47.4f, 11.6f, 6.6f, 480), (11.6f, 22.4f, 5.4f, 300), (10.6f, 32.6f, 4.6f, 240), (17.2f, 21, 3.4f, 150), (13, 47.6f, 3.6f, 170), (51.6f, 40.6f, 3.6f, 220), (36, 8.4f, 4, 110),
    ];

    /// <summary>The river: from the pond of the mill down to the sea (cells), half its width at the water, cm; its water is still, the waves end at its mouth.</summary>
    private static readonly (float C, float R, float Half)[] River =
    [
        (43.7f, 40.5f, 240), (42.8f, 40.6f, 470), (41.6f, 40.7f, 540), (40.5f, 41.3f, 420), (39.95f, 42.1f, 330), (39.85f, 43.2f, 330), (40.2f, 44.6f, 330), (40.3f, 46.2f, 330), (40.1f, 47.8f, 330), (40, 49.2f, 330),
        (40.4f, 50.4f, 350), (41.3f, 51.6f, 390), (42.2f, 52.7f, 430), (42.5f, 54, 560), (42.6f, 55.4f, 900), (42.6f, 57, 1300),
    ];

    /// <summary>The pond in the forest: its middle (cells), its radius, its level.</summary>
    private static readonly (float C, float R, float Radius, float Level) Pond = (12.6f, 36.4f, 2.1f, -42);

    // ---------------------------------------------------------------- noise

    private static float Hash(int x, int z, int seed)
    {
        unchecked
        {
            uint h = (uint)(x * 374761393 + z * 668265263 + seed * 1274126177);
            h = (h ^ h >> 13) * 1274126177;
            h = (h ^ h >> 16) * 2246822519;
            return ((h ^ h >> 13) & 0xFFFFFF) / 16777216f;
        }
    }

    /// <summary>Smooth noise, −1…1, its hills about <paramref name="size"/> cm apart.</summary>
    private static float Noise(float x, float z, float size, int seed)
    {
        x /= size;
        z /= size;
        int x0 = (int)MathF.Floor(x), z0 = (int)MathF.Floor(z);
        float fx = x - x0, fz = z - z0;
        fx = fx * fx * (3 - 2 * fx);
        fz = fz * fz * (3 - 2 * fz);
        float a = Hash(x0, z0, seed) * (1 - fx) + Hash(x0 + 1, z0, seed) * fx, b = Hash(x0, z0 + 1, seed) * (1 - fx) + Hash(x0 + 1, z0 + 1, seed) * fx;
        return (a * (1 - fz) + b * fz) * 2 - 1;
    }

    internal static float Rough(float x, float z, float size, int seed) => Noise(x, z, size, seed) * 0.6f + Noise(x, z, size * 0.47f, seed + 1) * 0.28f + Noise(x, z, size * 0.21f, seed + 2) * 0.12f;

    internal static float Smooth(float a, float b, float v)
    {
        float t = Math.Clamp((v - a) / (b - a), 0, 1);
        return t * t * (3 - 2 * t);
    }

    internal static float Lerp(float a, float b, float t) => a + (b - a) * t;

    /// <summary>The place of a point given in cells.</summary>
    public static Vector2 At(float c, float r) => new((c - Cells / 2) * Cell, (r - Cells / 2) * Cell);

    // ---------------------------------------------------------------- maps, a number for every metre

    private const int MapSide = (int)(Cells * Cell / 100) + 1;

    /// <summary>A number for every metre of the level.</summary>
    private sealed class Map
    {
        public readonly float[] Values = new float[MapSide * MapSide];

        public Map(Func<float, float, float>? make = null)
        {
            if (make != null)
                Parallel.For(0, MapSide, z =>
                {
                    for (int x = 0; x < MapSide; x++)
                        Values[z * MapSide + x] = make((x - MapSide / 2) * 100f, (z - MapSide / 2) * 100f);
                });
        }

        /// <summary>Every number becomes the mean of those round it, so many metres to each side.</summary>
        public void Blur(int by)
        {
            var from = (float[])Values.Clone();
            foreach (var (step, line) in new[] { (1, MapSide), (MapSide, 1) })
            {
                Parallel.For(0, MapSide, k =>
                {
                    for (int i = 0; i < MapSide; i++)
                    {
                        float sum = 0;
                        for (int d = -by; d <= by; d++)
                            sum += from[k * line + Math.Clamp(i + d, 0, MapSide - 1) * step];
                        Values[k * line + i * step] = sum / (2 * by + 1);
                    }
                });
                Values.CopyTo(from, 0);
            }
        }

        public float this[float x, float z]
        {
            get
            {
                float gx = Math.Clamp(x / 100 + MapSide / 2, 0, MapSide - 1.001f), gz = Math.Clamp(z / 100 + MapSide / 2, 0, MapSide - 1.001f);
                int x0 = (int)gx, z0 = (int)gz, i = z0 * MapSide + x0;
                float fx = gx - x0, fz = gz - z0;
                return (Values[i] * (1 - fx) + Values[i + 1] * fx) * (1 - fz) + (Values[i + MapSide] * (1 - fx) + Values[i + MapSide + 1] * fx) * fz;
            }
        }
    }

    private Map _shore = null!, _cliff = null!, _built = null!, _road = null!, _river = null!, _wood = null!, _walls = null!;

    /// <summary>Metres inland from the shore; less than 0 — in the sea.</summary>
    public float Inland(float x, float z) => _shore[x, z];

    private static Vector2 Spline(Vector2 a, Vector2 b, Vector2 c, Vector2 d, float t) =>
        0.5f * (2 * b + (c - a) * t + (2 * a - 5 * b + 4 * c - d) * t * t + (3 * b - a - 3 * c + d) * t * t * t);

    private void MakeShore()
    {
        const int parts = 10;
        int n = Shore.Length;
        var line = new List<(Vector2 P, float Cliff)>();
        for (int i = 0; i < n; i++)
        {
            Vector2 K(int k) => At(Shore[(k + n) % n].C, Shore[(k + n) % n].R);
            for (int k = 0; k < parts; k++)
                line.Add((Spline(K(i - 1), K(i), K(i + 1), K(i + 2), k / (float)parts), Lerp(Shore[i].Cliff, Shore[(i + 1) % n].Cliff, k / (float)parts)));
        }
        var cliff = new Map();
        _shore = new Map((x, z) =>
        {
            var p = new Vector2(x, z);
            float best = float.MaxValue, kind = 0;
            bool inside = false;
            for (int i = 0; i < line.Count; i++)
            {
                var (a, b) = (line[i].P, line[(i + 1) % line.Count].P);
                var ab = b - a;
                float t = Math.Clamp(Vector2.Dot(p - a, ab) / ab.LengthSquared(), 0, 1), d = Vector2.DistanceSquared(p, a + ab * t);
                if (d < best)
                    (best, kind) = (d, Lerp(line[i].Cliff, line[(i + 1) % line.Count].Cliff, t));
                if (a.Y > p.Y != b.Y > p.Y && p.X < ab.X * (p.Y - a.Y) / ab.Y + a.X)
                    inside = !inside;
            }
            float metres = MathF.Sqrt(best) / 100 * (inside ? 1 : -1);
            foreach (var islet in Islets)
                if (islet.Radius * Cell / 100 - Vector2.Distance(p, At(islet.C, islet.R)) / 100 is var isle && isle > metres)
                    (metres, kind) = (isle, 1);
            cliff.Values[((int)MathF.Round(z / 100) + MapSide / 2) * MapSide + (int)MathF.Round(x / 100) + MapSide / 2] = kind;
            // no shore is as smooth as a line drawn by hand; the quay is
            float calm = 1 - Quayside(x, z);
            return metres + (Noise(x, z, 4400, 10) * 5 + Rough(x, z, 1500, 11) * 6.4f + Noise(x, z, 420, 12) * 1.5f) * calm;
        });
        // a beach does not turn into a cliff at a line, neither on land nor under the sea: the kinds run into one another, and far out all of it is sea floor
        for (int i = 0; i < cliff.Values.Length; i++)
            cliff.Values[i] = Lerp(0.5f, cliff.Values[i], Smooth(-24, -7, _shore.Values[i]));
        for (int turn = 0; turn < 2; turn++)
            cliff.Blur(4);
        _cliff = cliff;
    }

    /// <summary>The stone edge of the harbour: the land ends at a line there; on both sides of it the banks are as they grew.</summary>
    private const float QuayColumn = 49.7f, QuayFrom = 25.1f, QuayTo = 29.5f;
    private static bool Quay(float x, float z) => Quayside(x, z) > 0.5f;
    private static float Quayside(float x, float z) => x < (QuayColumn - 6 - Cells / 2) * Cell || x > (QuayColumn + 3.4f - Cells / 2) * Cell ? 0
        : Smooth(QuayFrom - 0.55f, QuayFrom + 0.05f, z / Cell + Cells / 2) * Smooth(QuayTo + 0.55f, QuayTo - 0.05f, z / Cell + Cells / 2) * Smooth(QuayColumn + 3.4f, QuayColumn + 1.6f, x / Cell + Cells / 2);

    /// <summary>How far a place is from the nearest of some cells, cells.</summary>
    private static Map AwayFrom(IReadOnlyCollection<(int Column, int Row)> cells) => new((x, z) =>
    {
        float c = x / Cell + Cells / 2, r = z / Cell + Cells / 2, best = 100;
        foreach (var (cc, cr) in cells)
        {
            float dx = MathF.Max(MathF.Max(cc - c, c - cc - 1), 0), dz = MathF.Max(MathF.Max(cr - r, r - cr - 1), 0), d = dx * dx + dz * dz;
            if (d < best)
                best = d;
        }
        return MathF.Sqrt(best);
    });

    /// <summary>How far a place is from a broken line, cm, less half its width there.</summary>
    private static float ToLine(ReadOnlySpan<(Vector2 P, float Half)> line, Vector2 p)
    {
        float best = 1e9f;
        for (int i = 0; i + 1 < line.Length; i++)
        {
            var ab = line[i + 1].P - line[i].P;
            float t = Math.Clamp(Vector2.Dot(p - line[i].P, ab) / ab.LengthSquared(), 0, 1);
            best = MathF.Min(best, Vector2.Distance(p, line[i].P + ab * t) - Lerp(line[i].Half, line[i + 1].Half, t));
        }
        return best;
    }

    /// <summary>The points of a way in cells, smoothed, with half its width.</summary>
    private static (Vector2 P, float Half)[] Smoothed(IReadOnlyList<(float C, float R, float Half)> way, int parts = 6)
    {
        var line = new List<(Vector2, float)>();
        Vector2 K(int k) => At(way[Math.Clamp(k, 0, way.Count - 1)].C, way[Math.Clamp(k, 0, way.Count - 1)].R);
        for (int i = 0; i + 1 < way.Count; i++)
            for (int k = 0; k < parts; k++)
                line.Add((Spline(K(i - 1), K(i), K(i + 1), K(i + 2), k / (float)parts), Lerp(way[i].Half, way[i + 1].Half, k / (float)parts)));
        line.Add((K(way.Count - 1), way[^1].Half));
        return [.. line];
    }

    // ---------------------------------------------------------------- heights

    /// <summary>The shape of the land before the countries of the game's levels are laid into it.</summary>
    private void RaiseLand()
    {
        var ground = _m.Ground;
        var river = Smoothed(River);
        _river = new Map((x, z) => ToLine(river, new Vector2(x, z)));
        Parallel.For(0, ground.H, gz =>
        {
            for (int gx = 0; gx < ground.W; gx++)
            {
                int i = gz * ground.W + gx;
                var p = ground.PlaceOf(gx, gz);
                ground.Heights[i] = LandAt(p.X, p.Y);
            }
        });
    }

    private float LandAt(float x, float z)
    {
        float d = _shore[x, z], cliff = Smooth(0.25f, 0.75f, _cliff[x, z]);
        // a beach goes down to the water by six in a hundred, and on under it
        float beach = d >= 0 ? Sea - 4 + MathF.Min(d * 6.6f, 204) : d > -11 ? Sea - 4 + d * 7.5f : MathF.Max(Sea - 86 + (d + 11) * 15, -560);
        if (d > 24)
            beach = Lerp(beach, 0, Smooth(24, 34, d));
        // rocks stand out of deep water
        float edge = 8 + Rough(x, z, 700, 21) * 60;
        float steep = d >= 0 ? Lerp(Sea - 60, edge, Smooth(0.2f, 3.4f, d)) : MathF.Max(Sea - 60 + d * 34, -600);
        float h = Lerp(beach, steep, cliff);
        if (Quayside(x, z) is > 0 and var quay)
            h = Lerp(h, x < (QuayColumn - Cells / 2) * Cell ? 0 : MathF.Min(-430, h), quay);

        float free = Smooth(0.6f, 2.6f, _built[x, z]), dry = Smooth(6, 26, d);
        // what is built stands on level land, on the shore too
        h = Lerp(h, 0, (1 - Smooth(0.32f, 1.5f, _built[x, z])) * (x < (QuayColumn - Cells / 2) * Cell ? 1 : 1 - Quayside(x, z)));
        // hills and the uneven ground of meadows
        float up = 0;
        foreach (var hill in Hills)
        {
            var at = At(hill.C, hill.R);
            float far = Vector2.Distance(at, new Vector2(x, z)) / (hill.Radius * Cell) * (1 + 0.16f * Noise(x, z, 900, 31));
            if (far < 1)
                up += hill.Height * Smooth(1, 0.12f, far) * (1 + 0.14f * Noise(x, z, 520, 32));
        }
        up *= MathF.Max(Smooth(3, 14, d), cliff * Smooth(0.6f, 4, d));
        up += (Rough(x, z, 2600, 33) * 26 + Noise(x, z, 640, 34) * 7) * dry;
        h += up * free;
        // the hill the crypt lies in: the land goes up to its walls from outside
        h = MathF.Max(h, Lerp(h, CryptHill(x, z), Smooth(0, 1, CryptHill(x, z) / 300)));
        // the river and its banks
        float river = _river[x, z];
        if (river < 900)
        {
            float bed = Sea - 34 - 26 * Smooth(0, -260, river) - 60 * Smooth(52.6f, 55, z / Cell + Cells / 2);
            float bank = river <= 0 ? bed : Lerp(Sea - 34, h, Smooth(0, 520 + 160 * Noise(x, z, 500, 35), river));
            h = Lerp(h, MathF.Min(h, bank), Smooth(0.28f, 0.6f, _built[x, z]));
        }
        // the pond
        float pond = Vector2.Distance(At(Pond.C, Pond.R), new Vector2(x, z)) / Cell + 0.35f * Noise(x, z, 480, 36);
        if (pond < Pond.Radius + 2)
            h = pond < Pond.Radius ? Pond.Level - 74 * Smooth(Pond.Radius, 0.4f, pond) : Lerp(Pond.Level, MathF.Max(h, Pond.Level + 30), Smooth(Pond.Radius, Pond.Radius + 2, pond));
        return h;
    }

    /// <summary>The river goes on through the edge of the farm: its bed is dug again where the land of the game's level has closed it.</summary>
    private void DigRiver()
    {
        var ground = _m.Ground;
        for (int gz = (int)(40 * GroundCanvas.T); gz < 44 * GroundCanvas.T; gz++)
            for (int gx = 37 * GroundCanvas.T; gx < 46 * GroundCanvas.T; gx++)
            {
                var p = ground.PlaceOf(gx, gz);
                float river = _river[p.X, p.Y], r = p.Y / Cell + Cells / 2;
                if (river > 520)
                    continue;
                int i = gz * ground.W + gx;
                float bed = Sea - 32 - 22 * Smooth(0, -240, river), bank = river <= 0 ? bed : Lerp(Sea - 32, ground.Heights[i], Smooth(0, 480, river));
                ground.Heights[i] = Lerp(ground.Heights[i], MathF.Min(ground.Heights[i], bank), Smooth(43.6f, 42.6f, r) * Smooth(0.28f, 0.6f, _built[p.X, p.Y]));
                if (river < 60)
                    ground.Lay(RiverBed, gx, gz, Smooth(60, -30, river) * Smooth(43.6f, 42.6f, r));
            }
    }

    private (int C0, int R0, int C1, int R1) _crypt;
    /// <summary>The cells the hill over the crypt covers: its halls and what lies between them.</summary>
    private HashSet<(int, int)> _hill = [];
    private float CryptHill(float x, float z)
    {
        float c = x / Cell + Cells / 2, r = z / Cell + Cells / 2;
        float dx = MathF.Max(MathF.Max(_crypt.C0 - c, c - _crypt.C1), 0), dz = MathF.Max(MathF.Max(_crypt.R0 - r, r - _crypt.R1), 0), away = MathF.Sqrt(dx * dx + dz * dz);
        if (away > 5)
            return 0;
        // the way in stays level
        float way = Smooth(0.75f, 2.1f, MathF.Max(MathF.Abs(r - CryptDoor.R), (_crypt.C1 - 0.4f - c) * 4));
        return 292 * (1 - Smooth(0.25f, 4.4f + 0.5f * Noise(x, z, 800, 41), away)) * way;
    }

    // ---------------------------------------------------------------- what covers it

    private const string Grass = "grassy", Sand = "beach flat", Wet = "mat surf", Pebbles = "mat riverbed", Rock = "mat rock", Forest = "mat frst a", Earth = "earthy", Stones = "stonesearth", Dry = "stonesgrass",
        Pavement = "mat pvmnt", Slabs = "mat pvmna", Dirt = "mat dirt", Field = "mat farmlnd", RiverBed = "river";

    /// <summary>The paint of the open land, before the countries of the game's levels are laid into it.</summary>
    private void PaintLand()
    {
        var ground = _m.Ground;
        foreach (var layer in new[] { Grass, Sand, Wet, Pebbles, Rock, Forest, Earth, Stones, Dry, Pavement, Slabs, Dirt, Field, RiverBed })
            ground.Of(layer);
        Parallel.For(0, ground.H, gz =>
        {
            for (int gx = 0; gx < ground.W; gx++)
            {
                var p = ground.PlaceOf(gx, gz);
                float x = p.X, z = p.Y, h = ground.Heights[gz * ground.W + gx], d = _shore[x, z], cliff = Smooth(0.25f, 0.75f, _cliff[x, z]);
                float rough = Rough(x, z, 520, 51), wide = Rough(x, z, 2200, 52);
                // meadows: thinner grass and bare earth here and there
                ground.Lay(Dry, gx, gz, Smooth(0.18f, 0.5f, wide) * 0.75f);
                ground.Lay(Earth, gx, gz, Smooth(0.34f, 0.6f, rough + wide * 0.3f) * 0.7f);
                ground.Lay(Forest, gx, gz, Smooth(0.25f, 0.75f, _wood[x, z] + rough * 0.35f) * 0.9f);
                // the shore
                float sandy = (1 - cliff) * Smooth(23, 15, d + rough * 9) * (1 - Quayside(x, z)) * Smooth(0.15f, 1.1f, _built[x, z] + rough * 0.9f);
                ground.Lay(Sand, gx, gz, sandy);
                float under = Smooth(Sea + 34, Sea + 8, h + rough * 10) * Smooth(40, 30, d);
                // (far out it is all the same: nobody sees it, and it packs well)
                float near = Smooth(-17, -7, d + rough * 4);
                ground.Lay(Wet, gx, gz, under * (1 - cliff * 0.75f * near));
                if (d < 6)
                {
                    ground.Lay(Pebbles, gx, gz, under * Smooth(0.12f, 0.4f, rough + cliff * 0.5f) * 0.9f * near);
                    ground.Lay(Rock, gx, gz, cliff * Smooth(5.5f, 2.6f, d + rough * 2) * near);
                }
                // the river: stones in it, earth on its banks
                float river = _river[x, z];
                if (river < 420 && d > -2)
                {
                    ground.Lay(Stones, gx, gz, Smooth(420, 160, river + rough * 160) * 0.8f);
                    ground.Lay(RiverBed, gx, gz, Smooth(70, -40, river + rough * 60));
                }
                float pond = Vector2.Distance(At(Pond.C, Pond.R), p) / Cell + 0.35f * Noise(x, z, 480, 36);
                if (pond < Pond.Radius + 0.8f)
                {
                    ground.Lay(Earth, gx, gz, Smooth(Pond.Radius + 0.7f, Pond.Radius + 0.1f, pond + rough * 0.3f) * 0.85f);
                    ground.Lay(RiverBed, gx, gz, Smooth(Pond.Radius + 0.1f, Pond.Radius - 0.5f, pond + rough * 0.3f) * 0.8f);
                }
            }
        });
    }

    /// <summary>Whether the ground of a vertex may slide: not under a house, at the quay, on a cliff of the shore.</summary>
    private bool MayFall(int gx, int gz)
    {
        for (int k = 0; k < 4; k++)
            if (_m.OwnerOf(Math.Min((gx - (k & 1)) / GroundCanvas.T, Cells - 1), Math.Min((gz - (k >> 1)) / GroundCanvas.T, Cells - 1)) > 0)
                return false;
        var p = _m.Ground.PlaceOf(gx, gz);
        return Quayside(p.X, p.Y) < 0.02f && (_cliff[p.X, p.Y] < 0.5f || _shore[p.X, p.Y] > 4.5f);
    }

    /// <summary>Rock shows where the land is steep; called when all heights are there.</summary>
    private void PaintSlopes()
    {
        var ground = _m.Ground;
        Parallel.For(0, ground.H, gz =>
        {
            for (int gx = 0; gx < ground.W; gx++)
            {
                if (OwnerOfVertex(gx, gz) > 0)
                    continue;
                var p = ground.PlaceOf(gx, gz);
                float slope = ground.SlopeAt(p.X, p.Y, 40);
                if (slope > 0.55f)
                    ground.Lay(Rock, gx, gz, Smooth(0.62f, 1.05f, slope + Noise(p.X, p.Y, 260, 61) * 0.12f) * 0.95f);
            }
        });
    }

    /// <summary>
    /// At the walls of the crypt the land falls straight down to its floors. On such a slope the brushes of the game lay rock, whatever is painted there, and rock stands up to 80 cm higher than the land is said to be
    /// (<see cref="GroundRelief"/>): its teeth came out of the turf of the hill [SEEN: 25.12.2026]. Where the turf covers it there is a pavement now, which is flat - and which every block there has already, under
    /// the halls: there is room for eleven paints in one.
    /// </summary>
    private void PaintUnderHill()
    {
        var ground = _m.Ground;
        var cells = Piece(Crypt).Cells.Values.Select(c => _m.Corner(c.Column, c.Row)).Select(c => new Vector2(c.X, c.Z)).ToArray();
        var (lo, hi) = (cells.Aggregate(Vector2.Min) - new Vector2(200), cells.Aggregate(Vector2.Max) + new Vector2(Cell + 200));
        var ((x0, z0), (x1, z1)) = (ground.VertexAt(lo.X, lo.Y), ground.VertexAt(hi.X, hi.Y));
        for (int gz = z0; gz <= z1; gz++)
            for (int gx = x0; gx <= x1; gx++)
            {
                var p = ground.PlaceOf(gx, gz);
                float away = cells.Min(c => new Vector2(MathF.Max(MathF.Max(c.X - p.X, p.X - c.X - Cell), 0), MathF.Max(MathF.Max(c.Y - p.Y, p.Y - c.Y - Cell), 0)).Length());
                if (OwnerOfVertex(gx, gz) <= 0 || gx % GroundCanvas.T <= 2 || gz % GroundCanvas.T <= 2 || gx % GroundCanvas.T >= GroundCanvas.T - 2 || gz % GroundCanvas.T >= GroundCanvas.T - 2)
                    ground.Lay(Pavement, gx, gz, Smooth(100, 60, away) * Smooth(272, 288, MathF.Max(ground.Heights[gz * ground.W + gx], ground.HeightAt(p.X, p.Y))));
            }
    }

    private int OwnerOfVertex(int gx, int gz) => _m.OwnerOf(Math.Min(gx / GroundCanvas.T, Cells - 1), Math.Min(gz / GroundCanvas.T, Cells - 1));

    // ---------------------------------------------------------------- ways

    /// <summary>What a way is made of.</summary>
    private enum WayKind { Path, Road, Paved }

    private readonly List<((Vector2 P, float Half)[] Line, WayKind Kind)> _ways = [];

    private void Way(WayKind kind, float half, params (float C, float R)[] points) => _ways.Add((Smoothed(points.Select(p => (p.C, p.R, half)).ToList()), kind));

    private void PaintWays()
    {
        var ground = _m.Ground;
        foreach (var (line, kind) in _ways)
        {
            var min = line.Aggregate(new Vector2(1e9f), (a, b) => Vector2.Min(a, b.P)) - new Vector2(500);
            var max = line.Aggregate(new Vector2(-1e9f), (a, b) => Vector2.Max(a, b.P)) + new Vector2(500);
            var (x0, z0) = ground.VertexAt(min.X, min.Y);
            var (x1, z1) = ground.VertexAt(max.X, max.Y);
            Parallel.For(Math.Max(0, z0), Math.Min(ground.H, z1 + 1), gz =>
            {
                for (int gx = Math.Max(0, x0); gx <= Math.Min(ground.W - 1, x1); gx++)
                {
                    if (OwnerOfVertex(gx, gz) > 0)
                        continue;
                    var p = ground.PlaceOf(gx, gz);
                    float d = ToLine(line, p);
                    if (d > 260)
                        continue;
                    float rough = Rough(p.X, p.Y, 380, 71), on = Smooth(130, -70, d + rough * 130);
                    switch (kind)
                    {
                        case WayKind.Path:
                            ground.Lay(Earth, gx, gz, on * 0.9f);
                            ground.Lay(Stones, gx, gz, on * Smooth(0.1f, 0.45f, Noise(p.X, p.Y, 300, 72)) * 0.7f);
                            break;
                        case WayKind.Road:
                            ground.Lay(Stones, gx, gz, on);
                            // two ruts with grass between them
                            ground.Lay(Dirt, gx, gz, on * Smooth(0.0f, 0.5f, Noise(p.X, p.Y, 460, 73)) * 0.6f);
                            ground.Lay(Grass, gx, gz, Smooth(-130, -190, d) * Smooth(0.05f, 0.4f, Noise(p.X, p.Y, 340, 74)) * 0.65f);
                            break;
                        default:
                            ground.Lay(Stones, gx, gz, on);
                            ground.Lay(Pavement, gx, gz, on * Smooth(-0.45f, 0.1f, Rough(p.X, p.Y, 620, 75)));
                            ground.Lay(Grass, gx, gz, on * Smooth(0.28f, 0.5f, Rough(p.X, p.Y, 420, 76)) * 0.85f);
                            break;
                    }
                }
            });
        }
    }

    /// <summary>A field: its corners in cells, how many strips it has, whether they run north and south.</summary>
    private sealed record Plot(float C0, float R0, float C1, float R1, int Strips, bool South, string[] Paints);

    /// <summary>What was under the plough: along the road to the mill, on the slope over the beach, gardens under the wall of the town.</summary>
    private static readonly Plot[] Plots =
    [
        new(33.5f, 44.35f, 38.1f, 46.75f, 3, false, [Field, Dry, Field]),
        new(24.5f, 47.95f, 30.1f, 51.1f, 4, true, [Dry, Field, Earth, Field]),
        new(33.3f, 39.7f, 38, 41.75f, 5, true, [Earth, Field, Earth, Dry, Field]),
        new(19.1f, 47.6f, 23.1f, 50.2f, 3, false, [Field, Earth, Dry]),
    ];

    /// <summary>Strips of the fields, each with a colour of its own, a balk of grass between; the years have eaten their edges.</summary>
    private void PaintFields()
    {
        var ground = _m.Ground;
        foreach (var plot in Plots)
        {
            var (lo, hi) = (At(plot.C0, plot.R0), At(plot.C1, plot.R1));
            var (x0, z0) = ground.VertexAt(lo.X, lo.Y);
            var (x1, z1) = ground.VertexAt(hi.X, hi.Y);
            Parallel.For(z0, z1 + 1, gz =>
            {
                for (int gx = x0; gx <= x1; gx++)
                {
                    var p = ground.PlaceOf(gx, gz);
                    float rough = Rough(p.X, p.Y, 420, 85), edge = MathF.Min(MathF.Min(p.X - lo.X, hi.X - p.X), MathF.Min(p.Y - lo.Y, hi.Y - p.Y));
                    // the strips bend a little, as whoever led the plough did
                    float across = plot.South ? (p.X - lo.X + 60 * MathF.Sin(p.Y / 700)) / (hi.X - lo.X) : (p.Y - lo.Y + 50 * MathF.Sin(p.X / 800)) / (hi.Y - lo.Y);
                    float wide = (plot.South ? hi.X - lo.X : hi.Y - lo.Y) / plot.Strips, at = Math.Clamp(across, 0, 0.9999f) * plot.Strips;
                    int strip = (int)at;
                    float balk = MathF.Min(at - strip, strip + 1 - at) * wide;
                    float on = Smooth(0, 120, edge - 62 + rough * 60) * Smooth(26, 62, balk + rough * 34) * Smooth(40, 150, _road[p.X, p.Y]) * Smooth(0.2f, 0.5f, _walls[p.X, p.Y]) * Smooth(0.62f, 0.3f, Rough(p.X, p.Y, 900, 86));
                    if (on > 0)
                        ground.Lay(plot.Paints[strip], gx, gz, on * 0.94f);
                }
            });
        }
    }

    /// <summary>The streets, squares and yards of the town: paved where people went, overgrown along the walls and where the stones are gone.</summary>
    private void PaintTown()
    {
        var ground = _m.Ground;
        Parallel.For(TownRow * GroundCanvas.T, (TownRow + TownRows) * GroundCanvas.T + 1, gz =>
        {
            for (int gx = TownColumn * GroundCanvas.T; gx <= (TownColumn + TownColumns) * GroundCanvas.T; gx++)
            {
                if (OwnerOfVertex(gx, gz) > 0 || !InTown(Math.Min(gx / GroundCanvas.T, TownColumn + TownColumns - 1), Math.Min(gz / GroundCanvas.T, TownRow + TownRows - 1)))
                    continue;
                var p = ground.PlaceOf(gx, gz);
                float c = p.X / Cell + Cells / 2, r = p.Y / Cell + Cells / 2;
                // how much of a street it is: the main ones and the square wholly, the lanes less, the yards not at all
                float main = MathF.Max(MathF.Max(Smooth(30.6f, 31.05f, c) * Smooth(33.4f, 32.95f, c), Smooth(25.6f, 26.05f, r) * Smooth(28.4f, 27.95f, r)), Smooth(27.7f, 28.1f, c) * Smooth(36.3f, 35.9f, c) * Smooth(23.7f, 24.1f, r) * Smooth(30.3f, 29.9f, r));
                float lane = MathF.Max(MathF.Max(Smooth(19.7f, 20.1f, r) * Smooth(21.3f, 20.9f, r) * Smooth(31, 30.5f, c), Smooth(33.8f, 34.1f, r) * Smooth(35.3f, 34.9f, r) * Smooth(35.5f, 36.1f, c)), Smooth(30.7f, 31.1f, r) * Smooth(32.1f, 31.8f, r) * Smooth(25, 24.4f, c));
                float rough = Rough(p.X, p.Y, 560, 81), fine = Noise(p.X, p.Y, 170, 82), walls = Smooth(0.42f, 0.14f, _walls[p.X, p.Y]);
                ground.Lay(Stones, gx, gz, 0.35f + 0.6f * MathF.Max(main, lane));
                ground.Lay(Pavement, gx, gz, MathF.Max(main * Smooth(0.62f, 0.2f, rough), lane * Smooth(0.35f, -0.05f, rough) * 0.9f));
                ground.Lay(Dirt, gx, gz, (1 - main) * Smooth(0.05f, 0.45f, -rough + fine * 0.2f) * 0.5f);
                ground.Lay(Grass, gx, gz, MathF.Max(walls * Smooth(-0.35f, 0.25f, rough + fine * 0.4f), Smooth(0.3f + 0.3f * main, 0.55f + 0.3f * main, rough + fine * 0.25f)) * 0.92f);
            }
        });
    }

    // ---------------------------------------------------------------- water

    /// <summary>A cell of the sea.</summary>
    private static void LaySea(Ground ground, int tx, int tz, float level) => ground.SetPool(tx, tz, level, sea: true);

    /// <summary>A cell of still water.</summary>
    private static void LayPond(Ground ground, int tx, int tz, float level) => ground.SetPool(tx, tz, level);

    /// <summary>Lays the water on every cell whose ground goes under it; how many cells of the sea there are.</summary>
    private int LayWater(Ground ground)
    {
        int sea = 0;
        var land = _m.Ground;
        for (int r = 1; r < Cells - 1; r++)
            for (int c = 1; c < Cells - 1; c++)
            {
                if (_m.OwnerOf(c, r) != -1)
                    continue;
                float low = float.MaxValue;
                for (int z = 0; z <= GroundCanvas.T; z++)
                    for (int x = 0; x <= GroundCanvas.T; x++)
                        low = MathF.Min(low, land.Heights[(r * GroundCanvas.T + z) * land.W + c * GroundCanvas.T + x]);
                var middle = At(c + 0.5f, r + 0.5f);
                if (low < Sea && r < Mouth && _river[middle.X, middle.Y] < 700)
                    LayPond(ground, c, r, Sea);
                else if (low < Sea + Waves)
                {
                    LaySea(ground, c, r, Sea);
                    sea++;
                }
                else if (Vector2.Distance(middle, At(Pond.C, Pond.R)) < (Pond.Radius + 1.3f) * Cell && low < Pond.Level)
                    LayPond(ground, c, r, Pond.Level);
                else if (_puddles.Contains((c, r)) && low < PuddleLevel - 1)
                    LayPond(ground, c, r, PuddleLevel);
            }
        return sea;
    }

    /// <summary>The row the river ends at: the sea with its waves begins there.</summary>
    private const int Mouth = 53;
    private const float PuddleLevel = -6;
    private readonly HashSet<(int, int)> _puddles = [];

    /// <summary>Hollows of the streets where rain stands: a hand deep.</summary>
    private void Puddle(float c, float r, float radius)
    {
        var ground = _m.Ground;
        var at = At(c, r);
        var (x0, z0) = ground.VertexAt(at.X - radius * 1.4f, at.Y - radius * 1.4f);
        var (x1, z1) = ground.VertexAt(at.X + radius * 1.4f, at.Y + radius * 1.4f);
        for (int gz = z0; gz <= z1; gz++)
            for (int gx = x0; gx <= x1; gx++)
            {
                if (!ground.Inside(gx, gz) || OwnerOfVertex(gx, gz) > 0)
                    continue;
                var p = ground.PlaceOf(gx, gz);
                float d = Vector2.Distance(p, at) / radius + 0.3f * Noise(p.X, p.Y, 150, 91), deep = Smooth(1.15f, 0.35f, d);
                if (deep <= 0)
                    continue;
                ground.Heights[gz * ground.W + gx] -= 15 * deep;
                ground.Lay(Dirt, gx, gz, deep * 0.8f);
                _puddles.Add((Math.Min(gx / GroundCanvas.T, Cells - 1), Math.Min(gz / GroundCanvas.T, Cells - 1)));
            }
    }
}
