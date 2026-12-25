using System.Numerics;
using Eck.Core.Formats.Rfc;
using Eck.Core.Formats.Rft;

namespace Eck.Core.Levels;

/// <summary>What the brush of the ground does where it goes.</summary>
public enum GroundAct
{
    Raise,
    Lower,
    /// <summary>Bumps give way to the mean of what is round them.</summary>
    Smooth,
    /// <summary>All to one height: that of the place the stroke began at.</summary>
    Level,
    /// <summary>Small bumps, as trodden earth has.</summary>
    Rough,
    /// <summary>Grass, stones, sand: a layer of the palette.</summary>
    Paint,
    /// <summary>No ground there at all: one sees and falls through.</summary>
    Hole,
    Fill,
}

/// <summary>
/// One stroke of the brush over the ground of a level (0.9.70): it goes from place to place, and what it changed is one step of the undo. It works on cells that show the ground only; where a floor of a
/// set begins the ground keeps its height, and it is not dug away from under a wall.
/// </summary>
public sealed class GroundStroke(Ground ground, RfcGridChunk grid)
{
    private const int T = Ground.T;
    private readonly Dictionary<(int, int), Ground.Piece> _before = [];
    private readonly HashSet<(int, int)> _fresh = [];
    /// <summary>Heights before the stroke and how much of it each vertex has had: bumps are laid once, however long the brush rubs.</summary>
    private readonly Dictionary<(int, int), (float Was, float Had)> _rough = [];
    /// <summary>A block has as many layers as the game counts: the paint did not take there.</summary>
    public bool Full { get; private set; }

    /// <summary>Goes over a circle. <paramref name="amount"/> at its middle: centimetres for the acts that move the ground, a part of 1 for the others.</summary>
    public void Touch(GroundAct act, Vector2 at, float radius, float amount, string? layer = null, float level = 0)
    {
        if (!(radius > 0) || !float.IsFinite(at.X + at.Y + amount))
            return;
        var (x0, z0) = ground.VertexAt(at.X - radius, at.Y - radius);
        var (x1, z1) = ground.VertexAt(at.X + radius, at.Y + radius);
        var next = new List<(int X, int Z, float Y)>();
        for (int gz = Math.Max(0, z0 - 1); gz <= Math.Min(ground.Height * Ground.Q, z1 + 1); gz++)
            for (int gx = Math.Max(0, x0 - 1); gx <= Math.Min(ground.Width * Ground.Q, x1 + 1); gx++)
            {
                float d = Vector2.Distance(ground.PlaceOf(gx, gz), at) / radius;
                if (d >= 1 || !OnGround(gx, gz))
                    continue;
                float round = 0.5f + 0.5f * MathF.Cos(MathF.PI * d), y = ground.HeightOf(gx, gz);
                switch (act)
                {
                    case GroundAct.Raise:
                        next.Add((gx, gz, y + amount * round * Free(gx, gz, false)));
                        break;
                    case GroundAct.Lower:
                        next.Add((gx, gz, y - amount * round * Free(gx, gz, true)));
                        break;
                    case GroundAct.Level:
                        next.Add((gx, gz, y + (level - y) * Math.Clamp(amount * MathF.Min(1, round * 2), 0, 1) * Free(gx, gz, level < y)));
                        break;
                    case GroundAct.Smooth:
                        next.Add((gx, gz, y + (Mean(gx, gz) - y) * Math.Clamp(amount * round, 0, 1) * Free(gx, gz, false)));
                        break;
                    case GroundAct.Rough:
                    {
                        var (was, had) = _rough.TryGetValue((gx, gz), out var r) ? r : (y, 0);
                        had = MathF.Max(had, round);
                        _rough[(gx, gz)] = (was, had);
                        next.Add((gx, gz, was + Bumps(ground.PlaceOf(gx, gz)) * amount * had * Free(gx, gz, false)));
                        break;
                    }
                    case GroundAct.Paint:
                    {
                        // (the edge of paint is soft for a third of the brush only)
                        float part = Math.Clamp((1 - d) * 3, 0, 1) * Math.Clamp(amount, 0, 1);
                        if (part <= 0)
                            break;
                        Remember(gx, gz);
                        Full |= !ground.Paint(layer, gx, gz, part);
                        break;
                    }
                    case GroundAct.Hole or GroundAct.Fill:
                        if (d < 0.85f && ground.IsHole(gx, gz) != (act == GroundAct.Hole))
                        {
                            Remember(gx, gz);
                            ground.SetHole(gx, gz, act == GroundAct.Hole);
                        }
                        break;
                }
            }
        foreach (var (gx, gz, y) in next)
            if (MathF.Abs(ground.HeightOf(gx, gz) - y) > 0.001f)
            {
                Remember(gx, gz);
                ground.SetHeight(gx, gz, Math.Clamp(y, -3000, 3000));
            }
    }

    /// <summary>
    /// Digs a hollow and fills it: at the middle the bottom lies <paramref name="depth"/> under the water, at the edge of the circle the shore begins. Over every tile where the ground lies lower than the
    /// water a sheet of it is laid. <paramref name="bed"/> — the paint of the bottom.
    /// </summary>
    public void Pour(Vector2 at, float radius, float depth, float level, string? bed, bool sea = false)
    {
        if (!(radius > 0) || !float.IsFinite(at.X + at.Y + depth + level))
            return;
        var (x0, z0) = ground.VertexAt(at.X - radius, at.Y - radius);
        var (x1, z1) = ground.VertexAt(at.X + radius, at.Y + radius);
        for (int gz = Math.Max(0, z0); gz <= Math.Min(ground.Height * Ground.Q, z1); gz++)
            for (int gx = Math.Max(0, x0); gx <= Math.Min(ground.Width * Ground.Q, x1); gx++)
            {
                float d = Vector2.Distance(ground.PlaceOf(gx, gz), at) / radius;
                if (d >= 1 || !OnGround(gx, gz))
                    continue;
                // (a sea has a beach: its bottom goes down all the way to the middle of the brush)
                float deep = Math.Clamp((1 - d) * (sea ? 1.15f : 2), 0, 1), y = ground.HeightOf(gx, gz);
                deep = deep * deep * (3 - 2 * deep);
                // (a palm over the water where the shore begins)
                float goal = level + 8 - (depth + 8) * deep;
                if (y > goal)
                {
                    Remember(gx, gz);
                    ground.SetHeight(gx, gz, y + (goal - y) * Free(gx, gz, true));
                }
                if (bed != null && deep > 0.2f)
                {
                    Remember(gx, gz);
                    Full |= !ground.Paint(bed, gx, gz, Math.Clamp((deep - 0.2f) * 2, 0, 1));
                }
            }
        // (the waves of a sea run up the shore, over ground that lies higher than the calm water)
        foreach (var (tx, tz) in Tiles(at, radius))
            if (IsGround(tx, tz) && Lowest(tx, tz) < level + (sea ? GroundWater.RunsUp - 4 : -1))
                Water(tx, tz, new Pool(level, sea));
    }

    /// <summary>Takes the water away from the tiles under a circle; the hollow stays.</summary>
    public void Dry(Vector2 at, float radius)
    {
        foreach (var (tx, tz) in Tiles(at, radius))
            if (ground.Pools.ContainsKey((tx, tz)))
                Water(tx, tz, null);
    }

    private void Water(int tx, int tz, Pool? pool)
    {
        if (!_before.ContainsKey((tx, tz)))
            _before[(tx, tz)] = ground.Take(tx, tz);
        ground.SetPool(tx, tz, pool);
    }

    private float Lowest(int tx, int tz)
    {
        float low = float.MaxValue;
        for (int r = 0; r <= T; r++)
            for (int c = 0; c <= T; c++)
                low = MathF.Min(low, ground.HeightOf(tx * T + c, tz * T + r));
        return low;
    }

    /// <summary>The tiles a circle reaches into.</summary>
    private IEnumerable<(int X, int Z)> Tiles(Vector2 at, float radius)
    {
        var (x0, z0) = ground.VertexAt(at.X - radius, at.Y - radius);
        var (x1, z1) = ground.VertexAt(at.X + radius, at.Y + radius);
        for (int tz = Math.Max(0, z0 / T); tz <= Math.Min(ground.Height * Ground.Tiles - 1, z1 / T); tz++)
            for (int tx = Math.Max(0, x0 / T); tx <= Math.Min(ground.Width * Ground.Tiles - 1, x1 / T); tx++)
            {
                var (lo, hi) = (ground.PlaceOf(tx * T, tz * T), ground.PlaceOf((tx + 1) * T, (tz + 1) * T));
                if (Vector2.Distance(Vector2.Clamp(at, lo, hi), at) < radius)
                    yield return (tx, tz);
            }
    }

    /// <summary>
    /// A cell that had a floor of a set shows the ground now: flat at the height of the floor, going over into the ground of the cells beside it within a metre.
    /// </summary>
    public void Lay(int column, int row, Func<int, int, bool> wasGround)
    {
        var (tx, tz) = ground.TileOf(grid, column, row);
        if (tx < 0 || tz < 0 || tx >= ground.Width * Ground.Tiles || tz >= ground.Height * Ground.Tiles)
            return;
        bool Beside(int dx, int dz) => wasGround(column + dx, row + dz);
        bool left = Beside(-1, 0), right = Beside(1, 0), up = Beside(0, -1), down = Beside(0, 1);
        bool Kept(int c, int r) => c == 0 && left || c == T && right || r == 0 && up || r == T && down ||
            (c == 0 || c == T) && (r == 0 || r == T) && Beside(c == 0 ? -1 : 1, r == 0 ? -1 : 1);
        for (int r = 0; r <= T; r++)
            for (int c = 0; c <= T; c++)
                Remember(tx * T + c, tz * T + r);
        const float reach = 5;          // quads of 20 cm
        for (int r = 0; r <= T; r++)
            for (int c = 0; c <= T; c++)
            {
                int gx = tx * T + c, gz = tz * T + r;
                if (Kept(c, r))
                    continue;
                float sum = 0, weights = 0;
                foreach (var (there, ex, ez, far) in new[] { (left, 0, r, c), (right, T, r, T - c), (up, c, 0, r), (down, c, T, T - r) })
                    if (there && far < reach)
                    {
                        float w = 1 - far / reach;
                        sum += ground.HeightOf(tx * T + ex, tz * T + ez) * w;
                        weights += w;
                    }
                ground.SetHeight(gx, gz, weights > 1 ? sum / weights : sum);
                ground.SetHole(gx, gz, false);
                ground.Paint(null, gx, gz, 1);
            }
    }

    /// <summary>The tiles changed since the last time this was asked: they are drawn anew.</summary>
    public IReadOnlyList<(int X, int Z)> Fresh()
    {
        var list = _fresh.ToList();
        _fresh.Clear();
        return list;
    }

    /// <summary>What was there and what is now, tile by tile; null — nothing has changed.</summary>
    public GroundChange? End()
    {
        var pairs = _before.Values.Select(b => (Before: b, After: ground.Take(b.X, b.Z))).Where(p => !p.Before.SameAs(p.After)).ToList();
        return pairs.Count == 0 ? null : new GroundChange(pairs.Select(p => p.Before).ToList(), pairs.Select(p => p.After).ToList());
    }

    // ----------------------------------------------------------------

    /// <summary>The tiles that share a vertex are kept as they were before the stroke.</summary>
    private void Remember(int gx, int gz)
    {
        for (int tz = Math.Max(0, (gz - 1) / T); tz <= Math.Min(ground.Height * Ground.Tiles - 1, gz / T); tz++)
            for (int tx = Math.Max(0, (gx - 1) / T); tx <= Math.Min(ground.Width * Ground.Tiles - 1, gx / T); tx++)
            {
                if (gx < tx * T || gx > (tx + 1) * T || gz < tz * T || gz > (tz + 1) * T)
                    continue;
                if (!_before.ContainsKey((tx, tz)))
                    _before[(tx, tz)] = ground.Take(tx, tz);
                _fresh.Add((tx, tz));
            }
    }

    private bool IsGround(int tx, int tz)
    {
        var (column, row) = ground.CellOf(grid, tx, tz);
        return Ground.IsGround(grid, column, row);
    }

    /// <summary>The vertex is of a cell that shows the ground.</summary>
    private bool OnGround(int gx, int gz)
    {
        for (int tz = (gz - 1) / T; tz <= gz / T; tz++)
            for (int tx = (gx - 1) / T; tx <= gx / T; tx++)
                if (gx >= tx * T && gx <= (tx + 1) * T && gz >= tz * T && gz <= (tz + 1) * T && IsGround(tx, tz))
                    return true;
        return false;
    }

    /// <summary>
    /// How freely a vertex moves, 0…1: at the edge of a floor of a set not at all, 80 cm off wholly; <paramref name="down"/> — and by a wall it is not dug, or one would see under it.
    /// </summary>
    private float Free(int gx, int gz, bool down)
    {
        int tx = Math.Clamp(gx / T, 0, ground.Width * Ground.Tiles - 1), tz = Math.Clamp(gz / T, 0, ground.Height * Ground.Tiles - 1);
        float nearest = 4;
        for (int dz = -1; dz <= 1; dz++)
            for (int dx = -1; dx <= 1; dx++)
            {
                int nx = tx + dx, nz = tz + dz;
                float far = MathF.Sqrt(Far(gx, nx * T) + Far(gz, nz * T));
                if (far >= nearest)
                    continue;
                var (column, row) = ground.CellOf(grid, nx, nz);
                bool floor = GridBrush.IsBuilt(grid, column, row) && !Ground.IsGround(grid, column, row);
                if (floor)
                    nearest = far;
                else if (down && Ground.IsGround(grid, column, row))
                    nearest = MathF.Min(nearest, Wall(column, row, gx - nx * T, gz - nz * T));
            }
        return Math.Clamp(nearest / 4, 0, 1);
    }

    private static float Far(int g, int from)
    {
        float d = g < from ? from - g : g > from + T ? g - from - T : 0;
        return d * d;
    }

    /// <summary>How far, in quads, a place of a cell is from its nearest wall.</summary>
    private float Wall(int column, int row, int c, int r)
    {
        uint a = grid.Walls[row * grid.Width + column];
        float near = float.MaxValue;
        // the sides: −Z, −X, +Z, +X
        foreach (var (side, far) in new[] { (0, r), (1, c), (2, T - r), (3, T - c) })
            if (((a >> (4 * side)) & 0xF) != 0)
                near = MathF.Min(near, MathF.Abs(far));
        return near;
    }

    private float Mean(int gx, int gz)
    {
        float sum = 0;
        int n = 0;
        for (int dz = -3; dz <= 3; dz++)
            for (int dx = -3; dx <= 3; dx++)
                if (ground.Inside(gx + dx, gz + dz) && OnGround(gx + dx, gz + dz))
                {
                    sum += ground.HeightOf(gx + dx, gz + dz);
                    n++;
                }
        return n > 0 ? sum / n : ground.HeightOf(gx, gz);
    }

    /// <summary>Bumps of about a metre and of half of one, −1…1, always the same in the same place.</summary>
    private static float Bumps(Vector2 at) => 0.65f * Noise(at / 110) + 0.35f * Noise(at / 47 + new Vector2(31, 17));

    private static float Noise(Vector2 p)
    {
        int x = (int)MathF.Floor(p.X), z = (int)MathF.Floor(p.Y);
        float u = p.X - x, v = p.Y - z;
        u = u * u * (3 - 2 * u);
        v = v * v * (3 - 2 * v);
        static float Dice(int x, int z)
        {
            uint h = unchecked((uint)x * 374761393u + (uint)z * 668265263u);
            h = unchecked((h ^ (h >> 13)) * 1274126177u);
            return ((h ^ (h >> 16)) & 0xFFFF) / 32767.5f - 1;
        }
        float a = Dice(x, z) * (1 - u) + Dice(x + 1, z) * u, b = Dice(x, z + 1) * (1 - u) + Dice(x + 1, z + 1) * u;
        return a * (1 - v) + b * v;
    }
}

/// <summary>A stroke as one step of the undo: the tiles as they were and as they are.</summary>
public sealed record GroundChange(IReadOnlyList<Ground.Piece> Before, IReadOnlyList<Ground.Piece> After)
{
    public void Put(Ground ground, bool undo)
    {
        foreach (var p in undo ? Before : After)
            ground.Put(p);
    }
}
