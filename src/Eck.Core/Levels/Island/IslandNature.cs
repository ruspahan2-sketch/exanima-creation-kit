using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Formats.Rfc;

namespace Eck.Core.Levels.Island;

/// <summary>
/// What grows and lies on the island by itself. Every kind has its rule: how thick it stands where, how far it keeps from ways, houses and water. A wood is thick in its middle, with the great trees there,
/// thin at its edge; nothing grows in a wall, on a path, under a roof.
/// </summary>
public sealed partial class IslandLevel
{
    /// <summary>The woods: middle and radii in cells.</summary>
    private static readonly (float C, float R, float A, float B)[] Woods =
    [
        (12.8f, 25.4f, 7.2f, 10.4f), (11.9f, 41.4f, 4.4f, 5.4f), (48.6f, 17, 3.4f, 2.6f), (52, 36.8f, 3.4f, 3), (21.6f, 52.6f, 3.2f, 1.9f), (35.2f, 11.2f, 2, 2.6f), (47.6f, 53, 3.4f, 1.6f),
        (35.4f, 53, 1.8f, 1.2f), (7.4f, 13.4f, 1.4f, 3.6f), (21.8f, 41, 2, 1.4f), (37.4f, 10.4f, 1.9f, 1.8f), (44.8f, 8.2f, 2.2f, 1.7f), (51.4f, 13.2f, 1.8f, 2.6f),
    ];
    /// <summary>Glades: middle and radius in cells.</summary>
    private static readonly (float C, float R, float Radius)[] Glades = [(12.8f, 25.2f, 1.9f), (12.6f, 36.4f, 2.9f), (10.4f, 20, 1.3f), (47.4f, 11, 2.2f), (15.2f, 35.4f, 1.1f)];

    private void GrowWoods() => _wood = new Map((x, z) =>
    {
        float c = x / Cell + Cells / 2, r = z / Cell + Cells / 2, thick = 0;
        foreach (var w in Woods)
        {
            float d = MathF.Sqrt((c - w.C) * (c - w.C) / (w.A * w.A) + (r - w.R) * (r - w.R) / (w.B * w.B));
            thick = MathF.Max(thick, Smooth(1.05f, 0.55f, d + 0.22f * Rough(x, z, 1300, 101)));
        }
        foreach (var g in Glades)
            thick *= Smooth(g.Radius * 0.72f, g.Radius * 1.12f, MathF.Sqrt((c - g.C) * (c - g.C) + (r - g.R) * (r - g.R)));
        return thick;
    });

    private readonly Dictionary<string, float> _radius = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>How far a model reaches from its middle along the ground, cm.</summary>
    private float RadiusOf(string model)
    {
        if (_radius.TryGetValue(model, out float r))
            return r;
        try
        {
            foreach (var n in _game.ReadModel(new AssetPath("Objlib.rpk", model)).Nodes.Where(n => n.Mesh != null))
                r = MathF.Max(r, new Vector2(MathF.Abs(n.BoundsCenter.X) + n.BoundsHalf.X, MathF.Abs(n.BoundsCenter.Z) + n.BoundsHalf.Z).Length() * 0.72f);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or KeyNotFoundException)
        {
            r = 0;
        }
        return _radius[model] = r;
    }

    /// <summary>What already stands, in squares of half a metre: nothing grows through it.</summary>
    private bool[] _stands = [];
    private const int StandSide = (int)(Cells * Cell / 50);

    private void MarkWhatStands()
    {
        _stands = new bool[StandSide * StandSide];
        foreach (var p in _m.Furniture)
        {
            var q = p.Position;
            float r = MathF.Min(RadiusOf(p.Name.Text), 900) + 30;
            int x0 = Sq(q.X - r), x1 = Sq(q.X + r), z0 = Sq(q.Z - r), z1 = Sq(q.Z + r);
            for (int z = z0; z <= z1; z++)
                for (int x = x0; x <= x1; x++)
                {
                    float dx = x * 50f + 25 - StandSide * 25 - q.X, dz = z * 50f + 25 - StandSide * 25 - q.Z;
                    if (dx * dx + dz * dz <= r * r)
                        _stands[z * StandSide + x] = true;
                }
        }
    }

    private static int Sq(float v) => Math.Clamp((int)((v + StandSide * 25) / 50), 0, StandSide - 1);
    private bool Stands(Vector2 p) => _stands[Sq(p.Y) * StandSide + Sq(p.X)];
    private bool Stands(Vector2 p, float r) => Stands(p) || Stands(p + new Vector2(r, 0)) || Stands(p - new Vector2(r, 0)) || Stands(p + new Vector2(0, r)) || Stands(p - new Vector2(0, r));

    private void Mark(Vector2 q, float r)
    {
        for (int z = Sq(q.Y - r); z <= Sq(q.Y + r); z++)
            for (int x = Sq(q.X - r); x <= Sq(q.X + r); x++)
                _stands[z * StandSide + x] = true;
    }

    /// <summary>Goes over the island in steps and sets something where <paramref name="chance"/> says; every place is tried once, a little off its corner of the net.</summary>
    private int Scatter(int seed, float step, Func<Vector2, float> chance, Action<Vector2, float> set)
    {
        int count = 0, n = (int)(Cells * Cell / step);
        for (int z = 0; z < n; z++)
            for (int x = 0; x < n; x++)
            {
                var p = new Vector2((x + 0.12f + 0.76f * Hash(x, z, seed)) * step, (z + 0.12f + 0.76f * Hash(x, z, seed + 1)) * step) - new Vector2(Cells * Cell / 2);
                if (_shore[p.X, p.Y] < -14 || Hash(x, z, seed + 2) >= chance(p))
                    continue;
                set(p, Hash(x, z, seed + 3));
                count++;
            }
        return count;
    }

    private float Height(Vector2 p) => _m.Ground.HeightAt(p.X, p.Y);
    private float Slope(Vector2 p) => _m.Ground.SlopeAt(p.X, p.Y);
    private static (int C, int R) CellOf(Vector2 p) => ((int)MathF.Floor(p.X / Cell + Cells / 2), (int)MathF.Floor(p.Y / Cell + Cells / 2));

    /// <summary>Open ground where something may grow: no house, no street, no water, not too steep.</summary>
    private bool Grows(Vector2 p, float road, float house, float over = 50)
    {
        var (c, r) = CellOf(p);
        if (_m.OwnerOf(c, r) != -1 || _walls[p.X, p.Y] < house || _road[p.X, p.Y] < road || _hill.Contains((c, r)))
            return false;
        float h = Height(p);
        if (h < Sea + over || Vector2.Distance(p, At(Pond.C, Pond.R)) < (Pond.Radius + 0.7f) * Cell && h < Pond.Level + 6)
            return false;
        return Slope(p) < 0.75f;
    }

    private static readonly string[] Great = ["brlf_beechlrga01", "brlf_beechlrgb01", "brlf_oaklrga01"];
    private static readonly string[] Tall = ["brlf_beechmeda01", "brlf_beechmedb01", "brlf_beechmedc01", "brlf_oakmeda01", "brlf_oakmedb01"];
    private static readonly string[] Young = ["brlf_beechsmla01", "brlf_beechsmlb01", "brlf_oaksmla01"];
    private static readonly string[] Lone = ["treedeciduous01a", "treedeciduous05a", "treedeciduous07a", "treedeciduous08a", "brlf_oakmeda01", "brlf_oaklrga01"];
    private static readonly string[] Shrubs = ["bushdeciduous01a", "bushdeciduous02a", "bushdeciduous03a", "bushdeciduous04a", "bushdeciduous05a", "treedeciduous02a", "treedeciduous03a", "treedeciduous06a", "treedeciduous10a"];
    private static readonly string[] Ferns = ["fern_lady_a01", "fern_lady_a02", "fern_lady_a03", "fern_lady_a04", "fern_lady_b01", "fern_lady_b02", "fern_lady_b03"];
    private static readonly string[] Floor = ["brlf_plntgrnd2b1", "brlf_plntgrnd2c1", "brlf_plntgrnd2f1", "brlf_plntgrnd2f2", "brlf_plntgrnd2e2", "brlf_plntgrnd2a1", "bilberry_vld_a01", "bilberry_vld_a02", "bilberry_vld_b01"];
    private static readonly string[] Fallen = ["log_fallen_b01", "log_fallen_b02", "log_fallen_b03", "log_fallen_c01", "log_fallen_d01", "branch_bch_a01", "branch_bch_a02", "branch_bch_a03", "branch_bch_a04", "logstump", "logstump2", "stumptdca01"];
    private static readonly string[] Meadow = ["blueweed02_a01", "blueweed02_a02", "brlf_plntgrnd2e3", "bilberry_vld_a01", "ginger_lly_a01"];
    private static readonly string[] Boulders = ["rock_a01 ha01", "rock_a01 ha07", "rock_a01 ha08", "rock_a01 ha09", "rock_a01 ha10", "rock_a02 la05", "rock_a02 la10", "rock_a02 la11", "rock_a02 la16", "rock_a02 la35", "boulder a1",
        "boulder tnk2 a01", "boulder tnk2 a02", "boulder tnk2 a03"];
    private static readonly string[] Cliffs = ["rockcliffua1 v1", "rockcliffua1 v2", "rockcliffua1 v3", "rockcliffua1 v4", "rockcliffua1 v5", "rockcliffua2 a01", "rockcliffua2 a02", "rockcliffua2 a03", "rockcliffua2 a05"];
    private static readonly string[] TownTrees = ["treedeciduous03a", "treedeciduous06a", "treedeciduous04a", "tree_dead_b01"];
    private static readonly string[] Weeds = ["brlf_plntgrnd2b1", "brlf_plntgrnd2c1", "brlf_plntgrnd2e2", "fern_lady_b02", "brlf_plntgrnd2a1"];

    private string[] Known(string[] names) => [.. names.Where(_m.Has)];

    private void Plant()
    {
        MarkWhatStands();
        void Set(string[] kinds, Vector2 p, float dice, float mark, float up = 0, float least = 0.9f, float most = 1.12f)
        {
            string model = kinds[(int)(dice * 977) % kinds.Length];
            float size = least + (most - least) * (dice * 131 % 1);
            _m.Stand(model, p.X, p.Y, dice * 6100 % 6.283f, up, Matrix4x4.CreateScale(size));
            if (mark > 0)
                Mark(p, mark);
        }
        float Wood(Vector2 p) => _wood[p.X, p.Y];
        float Wild(Vector2 p, float size, int seed) => MathF.Max(0, Rough(p.X, p.Y, size, seed));

        // rocks of the shore first: the rest keeps off them
        var (boulders, cliffs) = (Known(Boulders), Known(Cliffs));
        int rocks = 0;
        rocks += Scatter(201, 330, p => _cliff[p.X, p.Y] > 0.5f && _walls[p.X, p.Y] > 0.7f && _shore[p.X, p.Y] is > -2.6f and < 3.4f && !Stands(p) ? 0.86f : 0,
            (p, d) => _m.Stand(cliffs[(int)(d * 977) % cliffs.Length], p.X, p.Y, d * 6100 % 6.283f, -30 - 90 * (d * 57 % 1), Matrix4x4.CreateScale(0.9f + 0.35f * (d * 131 % 1))));
        // where the land falls away steeply there is rock, not a stretched picture of it
        rocks += Scatter(206, 190, p => _cliff[p.X, p.Y] is var k && (k <= 0.5f || _shore[p.X, p.Y] > 3) && _m.OwnerOf(CellOf(p).C, CellOf(p).R) == -1 && !Quay(p.X, p.Y) && Height(p) > Sea - 60 && Slope(p) > 0.95f && !Stands(p, 60) && _road[p.X, p.Y] > 40
                && _walls[p.X, p.Y] > 0.62f && Vector2.Distance(p, At(CryptDoor.C, CryptDoor.R)) > 420 ? 0.8f : 0,
            (p, d) => Set(d * 57 % 1 < 0.5f ? cliffs : boulders, p, d, 70, -70 - 60 * (d * 57 % 1), 0.34f, 0.62f));
        rocks += Scatter(211, 520, p => _shore[p.X, p.Y] is > -13 and < 2 && !Quay(p.X, p.Y) && !Stands(p, 200) && _river[p.X, p.Y] > 500 ? 0.08f + 0.35f * _cliff[p.X, p.Y] + 0.2f * Wild(p, 2100, 212) : 0,
            (p, d) => Set(boulders, p, d, 160, -20 - 60 * (d * 57 % 1), 0.55f, 1.25f));
        rocks += Scatter(221, 900, p => Grows(p, 260, 0.6f) && !Stands(p, 150) ? 0.05f + 0.5f * Smooth(0.3f, 0.7f, Slope(p)) : 0, (p, d) => Set(boulders, p, d, 170, -45, 0.4f, 1));

        var (great, tall, young, lone, yard) = (Known(Great), Known(Tall), Known(Young), Known(Lone), Known(TownTrees));
        int trees = 0;
        trees += Scatter(231, 1020, p => Grows(p, 420, 0.75f) && !Stands(p, 260) ? 0.8f * Smooth(0.7f, 0.95f, Wood(p)) : 0, (p, d) => Set(great, p, d, 240, -6));
        trees += Scatter(241, 530, p => Grows(p, 290, 0.6f) && !Stands(p, 170) ? 0.86f * Smooth(0.25f, 0.7f, Wood(p)) : 0, (p, d) => Set(tall, p, d, 150, -6));
        trees += Scatter(251, 470, p => Grows(p, 200, 0.4f) && !Stands(p, 110) ? 0.55f * Smooth(0.08f, 0.35f, Wood(p)) : 0, (p, d) => Set(young, p, d, 90, -4));
        // single trees of the meadows and in the yards of the town
        trees += Scatter(261, 1500, p => Grows(p, 380, 0.7f) && !Stands(p, 260) && !Town(p) ? 0.3f * Smooth(0.3f, 0, Wood(p)) : 0, (p, d) => Set(lone, p, d, 220, -6));
        trees += Scatter(266, 760, p => Town(p) && !InStreet(p) && Grows(p, 0, 0.4f) && !Stands(p, 170) ? 0.34f : 0, (p, d) => Set(yard, p, d, 150, -4));

        var (shrubs, ferns, floor, fallen, meadow, weeds) = (Known(Shrubs), Known(Ferns), Known(Floor), Known(Fallen), Known(Meadow), Known(Weeds));
        int bushes = 0;
        bushes += Scatter(271, 430, p => Grows(p, 200, 0.32f) && !Stands(p, 90) && !InStreet(p) ? 0.1f + 0.42f * Smooth(0.05f, 0.3f, Wood(p)) * Smooth(0.95f, 0.5f, Wood(p)) + 0.2f * Wild(p, 1500, 272) : 0, (p, d) => Set(shrubs, p, d, 90, -4));
        bushes += Scatter(281, 260, p => Wood(p) > 0.35f && Grows(p, 90, 0.3f) && !Stands(p) ? 0.5f : 0, (p, d) => Set(d * 311 % 1 < 0.45f ? ferns : floor, p, d, 0, 0, 0.8f, 1.3f));
        bushes += Scatter(291, 1050, p => Wood(p) > 0.5f && Grows(p, 200, 0.4f) && !Stands(p, 200) ? 0.42f : 0, (p, d) => Set(fallen, p, d, 160, 2));
        bushes += Scatter(301, 520, p => Wood(p) < 0.3f && _shore[p.X, p.Y] > 24 && Grows(p, 110, 0.3f) && !Stands(p) && !InStreet(p) ? 0.14f + 0.3f * Wild(p, 900, 302) : 0, (p, d) => Set(meadow, p, d, 0, 0, 0.7f, 1.15f));
        // at the water of the pond
        bushes += Scatter(311, 170, p => Vector2.Distance(p, At(Pond.C, Pond.R)) / Cell is > 1.7f and < 2.75f && _road[p.X, p.Y] > 100 && Height(p) > Pond.Level - 30 ? 0.42f : 0,
            (p, d) => Set(d * 311 % 1 < 0.6f ? meadow : ferns, p, d, 0, 0, 0.8f, 1.3f));
        // weeds of the streets: along the walls
        bushes += Scatter(321, 210, p => Town(p) && _walls[p.X, p.Y] is > 0.15f and < 0.34f && Grows(p, -400, 0.15f) && !Stands(p) ? 0.3f : 0, (p, d) => Set(weeds, p, d, 0, 0, 0.7f, 1.1f));
        Notes.Add($"деревьев {trees}, кустов и трав {bushes}, камней {rocks}");
    }

    private static bool Town(Vector2 p) => CellOf(p) is var (c, r) && InTown(c, r);

    /// <summary>The streets, the market and the lanes; the rest of the town are yards.</summary>
    private static bool InStreet(Vector2 p)
    {
        float c = p.X / Cell + Cells / 2, r = p.Y / Cell + Cells / 2;
        return Town(p) && (c is > 30.7f and < 33.3f || r is > 25.7f and < 28.3f || c is > 27.7f and < 36.3f && r is > 23.7f and < 30.3f || c < 30.7f && r is > 19.8f and < 21.2f || c > 35.6f && r is > 33.8f and < 35.2f);
    }

    /// <summary>What the wind and the years brought into the streets.</summary>
    private void Litter()
    {
        var kinds = Known(["stoneloose a01", "stoneloose a03", "stoneloose a05", "stoneloose a08", "stick_bndle_a01", "branch_bch_a04", "planksn", "stoneloose a10", "barrel bits a1a", "planksf"]);
        Scatter(401, 240, p => InStreet(p) && _walls[p.X, p.Y] > 0.18f && CellOf(p) is var (c, r) && _m.OwnerOf(c, r) == -1 && !Stands(p) ? 0.16f : 0,
            (p, d) => _m.Stand(kinds[(int)(d * 977) % kinds.Length], p.X, p.Y, d * 6100 % 6.283f));
    }
}
