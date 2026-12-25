using System.Numerics;
using System.Text.RegularExpressions;
using Eck.Core.Formats.Rfc;
using Eck.Core.IO;

namespace Eck.Core.Levels.Island;

/// <summary>What stands between the houses and out on the land: put where people would have had it. Whole scenes — a stall with its goods, a woodpile — come out of the levels of the game.</summary>
public sealed partial class IslandLevel
{
    private static readonly Regex Street = new("^(hrta|brick|curb|pvmt|stoneloose|wall|column|pillar|bunting|rockfc|slum|sh_|sf_|fount_ls|cave|lamp|trim|doorst)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>A scene of a level of the game at a place of the island; <paramref name="turn"/> — degrees.</summary>
    private void Scene(string level, float c0, float r0, float c1, float r1, float c, float r, float turn = 0, Regex? leave = null)
    {
        var to = At(c, r);
        _m.PutScene(_m.Source(level), c0, r0, c1, r1, to, turn * MathF.PI / 180, new CountryOptions { Leave = leave ?? Street, Lights = false });
        Take(to, MathF.Max(c1 - c0, r1 - r0) * Cell * 0.55f);
    }

    private readonly List<(Vector2 At, float Radius)> _busy = [];
    private void Take(Vector2 at, float radius) => _busy.Add((at, radius));
    private bool Free(Vector2 p, float radius) => _busy.All(b => Vector2.DistanceSquared(b.At, p) > (b.Radius + radius) * (b.Radius + radius));

    private RfcPlacement Stand(string model, float c, float r, float turn = 0, float up = 0)
    {
        var p = At(c, r);
        return _m.Stand(model, p.X, p.Y, turn * MathF.PI / 180, up);
    }

    /// <summary>Something at a height of its own, not over the ground: in water, on a wall, in a house.</summary>
    private void Fixed(string model, float c, float r, float y, float turn = 0, Matrix4x4? lean = null)
    {
        var p = At(c, r);
        _m.Furniture.Add(new RfcPlacement { Name = Name16.From(model), LocalMatrix = (lean ?? Matrix4x4.Identity) * Matrix4x4.CreateRotationY(turn * MathF.PI / 180) * Matrix4x4.CreateTranslation(p.X, y, p.Y) });
    }

    private void Light(float c, float r, float up, float strength = 1.6f, float range = 900)
    {
        var p = At(c, r);
        _m.Lights.Add(LevelLight.NewNode(new Vector3(p.X, LevelMaker.Hanging + up, p.Y), new Vector3(1, 0.62f, 0.32f), strength, range));
    }

    /// <summary>A brazier that still burns: in a dead town, few.</summary>
    private void Fire(float c, float r, float strength = 1.7f, float range = 950)
    {
        Stand("brazier log a1on", c, r, _random.Next(360));
        Light(c, r, 175, strength, range);
        Take(At(c, r), 70);
    }

    /// <summary>Things along the walls of the houses: benches, barrels, woodpiles, what is left of a trade. How long each is along the wall and how deep it stands out from it, cm.</summary>
    private static readonly (string[] Models, float Long, float Deep, float Up)[] ByTheWall =
    [
        (["bench wdodm b01", "bench wdodm b04", "bench wdodm e01"], 265, 74, 0), (["barrel wdo1 a01", "barrel wdo1 a02", "barrel mtob a01", "barrel wdo1 a03"], 92, 92, 0), (["barrel wdo1 a02", "barrel wdo1 a01"], 92, 92, 0),
        (["crate mtob a04", "crate mtob a06", "crate mtob a07", "crate rusty a1"], 108, 108, 0), (["crate mtob b01", "crate mtob b02"], 156, 156, 0), (["logs_ly_d01", "logs_ly_e01"], 330, 84, 8), (["basket wckb a02", "basket wckb a04"], 72, 70, 0),
        (["sack a"], 110, 70, 14), (["cratel2", "cratel4", "cratel8", "cratel12"], 94, 94, 0), (["ladder wdo1 a02"], 108, 160, 2), (["planter wood a01"], 240, 110, 2), (["bench wdod b01"], 278, 52, 5), (["log store a01"], 300, 208, 0),
    ];

    /// <summary>Along every wall of a house that looks on a street or a yard: here a few things together, there nothing.</summary>
    private void DressWalls()
    {
        for (int r = TownRow; r < TownRow + TownRows; r++)
            for (int c = TownColumn; c < TownColumn + TownColumns; c++)
            {
                if (!InTown(c, r) || _m.OwnerOf(c, r) != -1)
                    continue;
                for (int side = 0; side < 4; side++)
                {
                    var (nc, nr) = RoomGrid.Neighbour(c, r, side);
                    if ((_m.Grid.Walls[r * Cells + c] >> (4 * side) & 0xF) != 7 || _m.OwnerOf(nc, nr) <= 0)
                        continue;
                    var towards = TestFacilityLevel.Outward(side);
                    var (wall, along) = (new Vector2(towards.X, towards.Z), new Vector2(-towards.Z, towards.X));
                    var border = At(c + 0.5f, r + 0.5f) + wall * 300;
                    // the wall is 75 cm thick on this side of the border; the corners stay free
                    float x = -215 + 60 * _random.NextSingle();
                    bool heap = _random.NextSingle() < 0.55f;
                    while (x < 200)
                    {
                        var kind = ByTheWall[_random.Next(ByTheWall.Length)];
                        if (x + kind.Long > 225 || !heap && _random.NextSingle() < 0.6f)
                        {
                            x += 80 + 90 * _random.NextSingle();
                            continue;
                        }
                        var at = border + along * (x + kind.Long / 2) - wall * (75 + kind.Deep / 2 + 6);
                        if (Free(at, kind.Long * 0.4f) && !NearDoor(at, 190))
                        {
                            // (what has a back stands with it to the wall)
                            float yaw = MathF.Atan2(-wall.X, -wall.Y) + (_random.NextSingle() - 0.5f) * 0.12f;
                            var place = kind.Models[0].StartsWith("bench wdodm", StringComparison.Ordinal) ? border + along * (x + kind.Long / 2) - wall * 95 : at;
                            _m.Stand(kind.Models[_random.Next(kind.Models.Length)], place.X, place.Y, yaw, kind.Up);
                            Take(at, kind.Long * 0.42f);
                        }
                        x += kind.Long + 14 + 60 * _random.NextSingle();
                    }
                }
            }
    }

    private bool NearDoor(Vector2 p, float within) => _m.Pieces.Any(piece => piece.Doorways.Any(d =>
        Vector2.Distance(p, At(d.Column + 0.5f, d.Row + 0.5f) + new Vector2(TestFacilityLevel.Outward(d.Side).X, TestFacilityLevel.Outward(d.Side).Z) * 390) < within));

    /// <summary>A fence of rails along a broken line, cells.</summary>
    private void Fence(params (float C, float R)[] line)
    {
        const float rail = 372;
        for (int i = 0; i + 1 < line.Length; i++)
        {
            var (a, b) = (At(line[i].C, line[i].R), At(line[i + 1].C, line[i + 1].R));
            int n = Math.Max(1, (int)MathF.Round(Vector2.Distance(a, b) / rail));
            for (int k = 0; k < n; k++)
            {
                // (here and there a length has gone)
                if (_random.NextSingle() < 0.08f)
                    continue;
                var p = Vector2.Lerp(a, b, (k + 0.5f) / n);
                _m.Stand($"fencerail b0{3 + _random.Next(4)}", p.X, p.Y, MathF.Atan2(-(b.Y - a.Y), b.X - a.X), -2);
                Take(p, 120);
            }
        }
    }

    private void DressTown()
    {
        // the market: stalls round an old statue, a well at its corner
        Scene("exanima07", 21.7f, 24.95f, 23.3f, 26.55f, 32, 26.95f);
        Scene("exanima07", 29.05f, 20.1f, 29.98f, 22.95f, 29.1f, 26.6f);
        Scene("exanima07", 32.65f, 21.9f, 33.95f, 23.95f, 34.9f, 28.7f, 180);
        Scene("exanima07", 23.05f, 28.05f, 24.9f, 29.7f, 34.7f, 25.1f, 90);
        Scene("exanima07", 28.1f, 29.1f, 29.6f, 30.95f, 29.2f, 29, 0);
        Stand("well ub5 round a", 30.2f, 24.6f);
        Take(At(30.2f, 24.6f), 260);
        Stand("noticeboard a", 33.45f, 30.05f, 180, 0);
        // what stood along the streets
        Scene("exanima07", 16.05f, 33.65f, 17.45f, 34.95f, 24.7f, 28.75f, 180);
        Scene("exanima07", 37.2f, 31.05f, 38.55f, 32.15f, 37.5f, 28.8f, 180);
        Scene("exanima07", 27.05f, 33.4f, 28.1f, 34.6f, 41.7f, 32.4f, 90);
        Scene("exanima07", 41, 30.15f, 43.1f, 31.1f, 37.4f, 25.35f, 180);
        Scene("exanima07", 17.05f, 31.05f, 17.95f, 31.98f, 27.6f, 20.45f, 90);
        Scene("exanima07", 38.95f, 31.05f, 40.4f, 32.2f, 40.4f, 25.4f, 180);
        // carts and barricades: they meant to hold the main street against what came from the north
        foreach (var (model, c, r, turn, up) in new[]
                 {
                     ("barricade c", 31.1f, 22.4f, 90f, 0f), ("barricade e", 32.35f, 22.2f, 78f, 0f), ("barricade f", 31.4f, 18.6f, 96f, 0f), ("barricade g", 32.7f, 18.4f, 60f, 40f), ("cart broken a", 32.5f, 19.7f, 35f, 73f),
                     ("cart broken b", 31.3f, 33.2f, 110f, 73f), ("cart wdo1 a01", 31.35f, 36.2f, 12f, 73f), ("barricade a", 24.4f, 26.4f, 8f, 0f), ("barricade b", 24.6f, 27.4f, -12f, 0f), ("barricade d", 40.4f, 26.4f, 30f, 0f),
                     ("cart wdo1 a03", 41.4f, 27.3f, 160f, 43f), ("cart mtob a01", 27.2f, 20.5f, 80f, 40f), ("cart wdo1 a02", 37.6f, 34.45f, 175f, 73f), ("barricade h", 24.3f, 27.9f, 20f, -8f),
                 })
        {
            Stand(model, c, r, turn, up);
            Take(At(c, r), 210);
        }
        // rubble under the breaches
        foreach (var (c, r, side) in Breaches)
        {
            var at = At(c + 0.5f, r + 0.5f) + new Vector2(TestFacilityLevel.Outward(side).X, TestFacilityLevel.Outward(side).Z) * 300;
            for (int i = 0; i < 34; i++)
            {
                var p = at + new Vector2(_random.NextSingle() * 2 - 1, _random.NextSingle() * 2 - 1) * 310;
                _m.Stand($"stoneloose a{1 + _random.Next(12):00}", p.X, p.Y, _random.NextSingle() * 6.28f, 3);
            }
            Take(at, 330);
        }
        // gardens and yards behind the houses
        Stand("planter wtle a01", 36.9f, 32.4f, 90, -4);
        Take(At(36.9f, 32.4f), 420);
        for (int i = 0; i < 24; i++)
        {
            var p = At(36.45f + i % 6 * 0.17f, 32 + i / 6 * 0.25f);
            _m.Stand(new[] { "crops_gdn_a01", "crops_gdn_b01", "crops_gdn_a02", "crops_gdn_b02" }[i / 6], p.X, p.Y, _random.NextSingle() * 6.28f, 12);
        }
        // where the watch had its practice, behind the guard house
        foreach (var (c, r) in new[] { (25.4f, 36.2f), (26.3f, 36.4f), (25.7f, 37.1f) })
            Stand("trainingdummy", c, r, _random.Next(360));
        Stand("archerytgt", 24.4f, 35.6f, 90);
        Stand("archerytgt", 24.4f, 36.4f, 80);
        Take(At(25.7f, 36.5f), 520);
        // fires that somebody keeps
        foreach (var (c, r) in new[] { (30.55f, 38.4f), (33.5f, 15.9f), (33.5f, 23.8f), (28.55f, 28.5f), (43.45f, 25.6f), (21.5f, 25.6f) })
            Fire(c, r);
        DressWalls();
    }

    private void DressHarbour()
    {
        // the quay: a wall of stone down into the water
        for (float r = QuayFrom + 0.45f; r < QuayTo; r += 1.14f)
            Fixed("wall_mossya b02", QuayColumn + 0.02f, r, -270, 90);
        // the pier: planks over beams, out to where a boat could lie
        for (int i = 0; i < 7; i++)
        {
            float c = QuayColumn + 0.35f + i * 0.8f;
            Fixed("walkway_a patha1", c, 27, 4, 90);
            Fixed("walkway_a patha1", c, 27.437f, 5, 90);
            Fixed("walkway_a beama1", c + 0.25f, 26.8f, -14, 90);
            Fixed("walkway_a beama1", c + 0.25f, 27.633f, -14, 90);
        }
        Take(At(QuayColumn + 2.6f, 27.2f), 1700);
        Fixed("rowboat a01", 52.6f, 26.25f, Sea - 14, 8);
        Fixed("rowboat a01", 51, 28.35f, Sea - 14, -12);
        // a boat that went down at the quay
        Fixed("rowboat a01b", 50.7f, 25.7f, Sea - 42, 70, Matrix4x4.CreateRotationX(0.5f));
        Fixed("rowboat a01a", 51.3f, 25.3f, Sea - 52, 40, Matrix4x4.CreateRotationZ(-0.4f));
        foreach (float r in new[] { 25.5f, 26.3f, 28.3f, 29.2f })
            Stand("post_boat a01", QuayColumn - 0.18f, r, 0, -120);
        // the yard of the harbour: a crane, a shed, goods nobody fetched
        Stand("crane a01", 48.7f, 25.6f, 90);
        Stand("shed_open hay a1", 46.6f, 30.1f, 0);
        Stand("shack wattle a01", 46.6f, 20.4f, 180);
        Take(At(48.7f, 25.6f), 420);
        Take(At(46.6f, 30.1f), 1000);
        Take(At(46.6f, 20.4f), 520);
        for (int i = 0; i < 60; i++)
        {
            // in heaps, as they were unloaded
            var heap = new[] { (47.6f, 25.4f), (48.7f, 28.9f), (46.2f, 25.6f), (48.6f, 30.2f) }[i % 4];
            var p = At(heap.Item1, heap.Item2) + new Vector2(_random.NextSingle() * 2 - 1, _random.NextSingle() * 2 - 1) * 260;
            if (!Free(p, 48) || MathF.Abs(p.Y - At(0, 27).Y) < 270)
                continue;
            _m.Stand(new[] { "crate mtob a04", "crate mtob a06", "barrel wdo1 a01", "barrel wdo1 a02", "sack a", "basket wckb a02", "crate mtob b01", "barrel mtob a02" }[_random.Next(8)], p.X, p.Y, _random.NextSingle() * 6.28f);
            Take(p, 52);
        }
        Fire(49.2f, 26.05f);
        Fire(49.2f, 28);
    }

    private void DressBeach()
    {
        // the wreck: what is left of the ship that brought him, and what the tide has thrown out
        var keel = At(27.35f, 54.72f);
        var lies = Matrix4x4.CreateRotationZ(-0.44f) * Matrix4x4.CreateRotationX(-0.05f) * Matrix4x4.CreateRotationY(1.02f) * Matrix4x4.CreateTranslation(keel.X, Height(keel) - 34, keel.Y);
        (Vector3, Vector3, float, float) Spar(float c0, float r0, float c1, float r1, float thick, float thin, float up0 = 0, float up1 = 0)
        {
            var (a, b) = (At(c0, r0), At(c1, r1));
            return (new Vector3(a.X, Height(a) + thick * 0.7f + up0, a.Y), new Vector3(b.X, Height(b) + thin * 0.7f + up1, b.Y), thick, thin);
        }
        var (hull, wood) = WreckMaker.Make(_game, "Wreck01", lies, [Spar(28.75f, 54.55f, 29.75f, 55.35f, 15, 10), Spar(28.9f, 55.25f, 29.6f, 54.75f, 8, 6, 14, 6)]);
        foreach (var record in wood)
            AddMesh(null, record);
        AddMesh(hull, null);
        for (int k = -2; k <= 2; k++)
            Take(keel + new Vector2(MathF.Sin(1.02f), MathF.Cos(1.02f)) * (k * 300), 300);
        Take(At(29.25f, 55), 260);
        void Place(string model, float c, float r, float turn, float up, float lean = 0) =>
            _m.Stand(model, At(c, r).X, At(c, r).Y, turn * MathF.PI / 180, up, Matrix4x4.CreateRotationX(lean * MathF.PI / 180));
        Place("rowboat a01a", 25.7f, 53.45f, 25, 10, 14);
        Place("rowboat a01", 32, 53.9f, -65, 4, 6);
        Take(At(25.7f, 53.45f), 330);
        Take(At(32, 53.9f), 280);
        for (int i = 0; i < 46; i++)
        {
            var p = At(26 + _random.NextSingle() * 8, 53.3f + _random.NextSingle() * 2.2f);
            if (!Free(p, 30))
                continue;
            string model = new[] { "planksn", "planksn2", "planksf", "barrel bits a1a", "barrel bits a1b", "barrel bits b1a", "crate mtob a06", "barrel wdo1 a02", "branch_bch_a01", "branch_bch_a03", "plankln", "stick_bndle_a01" }[_random.Next(12)];
            _m.Stand(model, p.X, p.Y, _random.NextSingle() * 6.28f, 2, Matrix4x4.CreateRotationX((_random.NextSingle() - 0.5f) * 0.12f));
        }
        // the fire of last night
        Stand("firepit_a01", 30.1f, 52.7f);
        Light(30.1f, 52.7f, 70, 1.3f, 700);
        Take(At(30.1f, 52.7f), 160);
        Stand("log_fallen_c03", 29.65f, 52.4f, 40, 4);
        Stand("log_fallen_c03", 30.55f, 52.5f, -50, 4);
    }

    private void DressTraderYard()
    {
        // his yard before the house: a cart, lights, goods, a fence round it with an opening to the road
        Stand("cart wdo1 a01", 25.1f, 46.1f, 60, 73);
        Take(At(25.1f, 46.1f), 300);
        foreach (var (model, c, r, turn) in new[] { ("crate mtob a04", 28.9f, 45.22f, 0f), ("barrel wdo1 a01", 29.1f, 45.24f, 40f), ("barrel wdo1 a02", 24.62f, 45.25f, 0f), ("crate mtob b01", 24.4f, 45.3f, 10f), ("sack a", 29.28f, 45.25f, 15f) })
            Stand(model, c, r, turn);
        Fire(28.45f, 45.35f, 2.2f, 1100);
        Fire(26.55f, 45.35f, 2.2f, 1100);
        Fence((24.1f, 41.5f), (23.6f, 41.5f), (23.6f, 47.3f), (26.3f, 47.3f));
        Fence((28.8f, 47.3f), (30.1f, 47.3f), (30.1f, 45.2f));
        Fence((24.1f, 41.5f), (30, 41.5f));
        Stand("bench wdodm b01", 26, 45.24f, 0);
        Stand("log store a01", 30.4f, 43.4f, 90);
        Take(At(30.4f, 43.4f), 200);
    }

    private void DressLand()
    {
        // the camp of those who came before: a tent, a fire, logs round it
        Stand("tent xaa02 01b", 12.4f, 24.3f, 205);
        Stand("firepit_a01", 13.1f, 25.6f);
        Light(13.1f, 25.6f, 70, 1.4f, 800);
        foreach (var (c, r, turn) in new[] { (12.7f, 25.95f, 60f), (13.65f, 25.8f, -50f), (13.2f, 26.15f, 5f) })
            Stand("llog1", c, r, turn, 2);
        Take(At(12.7f, 25), 800);
        foreach (var (model, c, r) in new[] { ("crate mtob a06", 11.7f, 25.2f), ("sack a", 11.9f, 25.4f), ("barrel wdo1 a03", 13.7f, 24.6f), ("sack a", 13.9f, 24.8f) })
            Stand(model, c, r, _random.Next(360));
        // the woodcutters: a hut at the pond, trunks, a pile
        Stand("shack wood a01", 15.3f, 35.6f, -100);
        Take(At(15.3f, 35.6f), 640);
        Stand("logs_ly_a01", 14.7f, 33.9f, 20);
        Take(At(14.7f, 33.9f), 300);
        foreach (var (c, r, turn) in new[] { (16.9f, 32.4f, 20f), (10.7f, 27.6f, 75f), (17.6f, 24.2f, 130f) })
        {
            Stand("log_fallen_b01", c, r, turn, 6);
            Take(At(c, r), 330);
        }
        // the orchard on the way to the farm: rows, some of the trees gone
        for (int row = 0; row < 5; row++)
            for (int k = 0; k < 5; k++)
            {
                if (_random.NextSingle() < 0.2f)
                    continue;
                var p = At(33.75f + k * 0.86f, 47.8f + row * 0.86f) + new Vector2(_random.NextSingle() - 0.5f, _random.NextSingle() - 0.5f) * 190;
                _m.Stand(new[] { "treedeciduous03a", "treedeciduous09a", "treedeciduous11a", "treedeciduous02a" }[_random.Next(4)], p.X, p.Y, _random.NextSingle() * 6.28f, -8, Matrix4x4.CreateScale(0.85f + 0.3f * _random.NextSingle()));
                Take(p, 190);
            }
        Fence((33.1f, 49), (33.1f, 47.1f), (37.7f, 47.1f), (37.7f, 51.9f), (33.1f, 51.9f), (33.1f, 50.2f));
        Stand("basket wckb a02", 33.5f, 49.4f);
        Stand("ladder wdo1 a05", 34.6f, 49, 30);
        // haystacks and a cart in the meadow of the hamlet
        foreach (var (c, r) in new[] { (22.2f, 43.2f), (22.8f, 44.1f), (11.4f, 45.6f) })
            Stand($"hayrotten0{1 + _random.Next(6)}", c, r, _random.Next(360));
    }

    /// <summary>A line of field stones, a good metre high, from point to point.</summary>
    private void StoneWall(params (float C, float R)[] line)
    {
        // (the walls of the game's yards, let into the ground)
        (string Model, float Long)[] kinds = [("wall_mossya c01", 610), ("wall_mossya c02", 672), ("wall_mossya c03", 860), ("wall_mossya b10", 420)];
        for (int k = 0; k + 1 < line.Length; k++)
        {
            var (a, b) = (At(line[k].C, line[k].R), At(line[k + 1].C, line[k + 1].R));
            var along = Vector2.Normalize(b - a);
            float whole = Vector2.Distance(a, b), x = 0;
            while (whole - x > 300)
            {
                var fits = kinds.Where(q => q.Long <= whole - x + 160).ToList();
                var kind = fits.Count > 0 ? fits[_random.Next(fits.Count)] : kinds[^1];
                var p = a + along * (x + kind.Long / 2);
                // here and there it has fallen
                if (_random.NextSingle() > 0.12f && _road[p.X, p.Y] > 150)
                {
                    _m.Stand(kind.Model, p.X, p.Y, MathF.Atan2(-along.Y, along.X) + (_random.Next(2) == 0 ? MathF.PI : 0), (kind.Model.Contains(" b", StringComparison.Ordinal) ? -165 : -70) - 22 * _random.NextSingle());
                    Take(p, kind.Long * 0.45f);
                }
                else if (_road[p.X, p.Y] > 150)
                    for (int i = 0; i < 7; i++)
                    {
                        var q = p + along * ((_random.NextSingle() - 0.5f) * kind.Long) + new Vector2(_random.NextSingle() - 0.5f, _random.NextSingle() - 0.5f) * 170;
                        _m.Stand($"stoneloose a{1 + _random.Next(12):00}", q.X, q.Y, _random.NextSingle() * 6.28f, 2);
                    }
                x += kind.Long - 14;
            }
        }
    }

    /// <summary>The fields between the town and the beach, the fold on the northern meadow.</summary>
    private void DressFields()
    {
        // walls where they end, the side of the road left open
        StoneWall((24.15f, 47.75f), (24.15f, 51.45f), (29.4f, 51.45f));
        StoneWall((18.7f, 47.4f), (18.7f, 50.5f), (22, 50.5f));
        StoneWall((38.5f, 44.2f), (38.5f, 46.95f));
        // the gardens have wattle round them
        foreach (var (model, c, r, turn) in new[] { ("fencewattle a03", 34.6f, 42.02f, 0f), ("fencewattle a05", 37.4f, 42.02f, 0f), ("fencewattle a05", 38.25f, 40.9f, 90f) })
        {
            Stand(model, c, r, turn);
            Take(At(c, r), 300);
        }
        // what still comes up in them: cabbages gone to seed, pumpkins
        for (int bed = 0; bed < 5; bed++)
            for (int row = 0; row < 3; row++)
                for (int k = 0; k < 9; k++)
                {
                    if (_random.NextSingle() < 0.42f)
                        continue;
                    var p = At(33.3f + (bed + 0.24f + row * 0.26f) * 0.94f, 39.95f + k * 0.195f) + new Vector2(_random.NextSingle() - 0.5f, _random.NextSingle() - 0.5f) * 34;
                    if (_walls[p.X, p.Y] < 0.3f || !Free(p, 20))
                        continue;
                    string model = bed == 3 ? "crops_pkin_a04" : new[] { "crops_gdn_a01", "crops_gdn_a02", "crops_gdn_a03", "crops_gdn_b01", "crops_gdn_b02", "crops_gdn_b03" }[(bed * 2 + _random.Next(2)) % 6];
                    if (bed != 3 || k % 3 == 0)
                        _m.Stand(model, p.X, p.Y, _random.NextSingle() * 6.28f, 2);
                }
        Stand("trough_log", 35.9f, 41.75f, 4);
        Stand("bucket mtob a01", 36.35f, 41.6f, 30);
        // sheaves nobody took in, a cart left in the field, a barrow of stones
        foreach (var (c, r, turn) in new[] { (34.4f, 45.1f, 20f), (36.7f, 45.7f, 100f), (26.4f, 49.4f, 70f), (28.8f, 48.8f, 160f), (20.6f, 48.4f, 40f), (21.8f, 49.4f, 120f) })
        {
            Stand($"hayrotten0{1 + _random.Next(6)}", c, r, turn);
            Take(At(c, r), 170);
        }
        Stand("cartwheel a01", 27.6f, 50.5f, 40, 4);
        // the fold of the northern meadow: walls of field stones round it, pens, a trough; whoever kept the sheep is long gone
        StoneWall((41.2f, 12.5f), (39.6f, 12.4f), (39.4f, 10.3f), (41.4f, 9.9f), (43.4f, 10.2f), (43.5f, 12.4f), (42.5f, 12.5f));
        Stand("uaa_kennel a01", 40.5f, 10.75f, 0);
        Stand("uaa_kennel a02", 42.4f, 10.7f, 0);
        Stand("trough_log", 41.4f, 11.6f, 12);
        foreach (var (c, r) in new[] { (40.2f, 11.7f), (42.8f, 11.5f) })
            Stand($"hayrotten0{1 + _random.Next(6)}", c, r, _random.Next(360));
        Take(At(41.4f, 11.2f), 1250);
    }

    private void DressHill()
    {
        // the ruins over the northern sea: a round place of the old faith, walls that stand and walls that lie
        Stand("pergola gotha 01", 47.4f, 11, 12);
        Take(At(47.4f, 11), 420);
        var middle = At(47.4f, 11);
        for (int i = 0; i < 9; i++)
        {
            float a = i * MathF.Tau / 9 + 0.2f, far = 860 + 60 * _random.NextSingle();
            var p = middle + new Vector2(MathF.Cos(a), MathF.Sin(a)) * far;
            // open to the south, where the way comes up
            if (a is > 1.1f and < 2.1f)
                continue;
            if (i % 3 == 1)
                _m.Stand("column gotha a01", p.X, p.Y, a, -4);
            else
                _m.Stand(new[] { "wall_mossya b10", "wall_mossya b09", "wall_mossya b01" }[_random.Next(3)], p.X, p.Y, -a + MathF.PI / 2, -30 - _random.Next(110));
            Take(p, 260);
        }
        for (int i = 0; i < 46; i++)
        {
            float a = _random.NextSingle() * MathF.Tau, far = 300 + 900 * _random.NextSingle();
            var p = middle + new Vector2(MathF.Cos(a), MathF.Sin(a)) * far;
            _m.Stand($"stoneloose a{1 + _random.Next(12):00}", p.X, p.Y, a * 7, 2);
        }
        Fire(47.4f, 11.95f, 2, 1100);
    }

    /// <summary>
    /// In every house one is meant to enter there is light enough to see where one treads: the lamps the rooms had in their own level, and where they are few a brazier in a free place.
    /// </summary>
    private void LightHouses()
    {
        MarkWhatStands();
        foreach (var piece in _m.Pieces.Where(p => p.Options.Roof != null && p.Name != "Часовня"))
        {
            var cells = piece.Cells.Values.ToList();
            int lit = _m.Lights.Count(l => l.LocalMatrix.Translation is var q && cells.Contains(CellOf(new Vector2(q.X, q.Z)))), want = Math.Max(1, (cells.Count + 4) / 8);
            foreach (var (c, r) in cells.OrderBy(k => Hash(k.Column, k.Row, 501)))
            {
                if (lit >= want)
                    break;
                // the freest corner of the cell
                var spots = new[] { (0.3f, 0.3f), (0.7f, 0.3f), (0.3f, 0.7f), (0.7f, 0.7f), (0.5f, 0.5f) }.Select(o => At(c + o.Item1, r + o.Item2)).Where(p => !Stands(p, 55)).ToList();
                if (spots.Count == 0)
                    continue;
                var at = spots[0];
                if (MathF.Abs(FloorAt(at)) > 40 || NearDoor(at, 160))
                    continue;
                float floor = FloorAt(at);
                _m.Furniture.Add(new RfcPlacement { Name = Name16.From("brazier log a1on"), LocalMatrix = Matrix4x4.CreateRotationY(Hash(c, r, 502) * 6.28f) * Matrix4x4.CreateTranslation(at.X, floor, at.Y) });
                _m.Lights.Add(LevelLight.NewNode(new Vector3(at.X, floor + 175, at.Y), new Vector3(1, 0.62f, 0.32f), 1.5f, 850));
                Mark(at, 60);
                lit++;
            }
        }
    }

    /// <summary>The pews, the altar and the lights of the chapel; stones of those who lay close to it.</summary>
    private void DressChapel()
    {
        var chapel = Piece("Часовня");
        // (the floor rises at the altar: everything stands on the ground of the house)
        void Inside(string model, float c, float r, float turn, float up = 0)
        {
            var p = At(c, r);
            if (_m.OwnerOf((int)c, (int)r) == chapel.Id)
                _m.Stand(model, p.X, p.Y, turn * MathF.PI / 180, up);
        }
        foreach (float r in new[] { 11.75f, 12.25f, 12.75f })
            foreach (float c in new[] { 30.7f, 32.3f })
                Inside("bench gotha a01", c, r, 0);
        foreach (var (c, turn) in new[] { (28.45f, 90f), (34.55f, -90f) })
            Inside("shrine gotha a1", c, 12.5f, turn);
        foreach (var (c, r) in new[] { (30.75f, 11.5f), (32.25f, 11.5f), (29, 11.5f), (34, 11.5f) })
        {
            Inside("brazier log a1on", c, r, 0);
            Light(c, r, 175, 2.2f, 1300);
        }
        // the grey day that comes in through the doors and the windows
        foreach (var (c, r) in new[] { (30.5f, 13.3f), (32.5f, 13.3f), (31.5f, 12.3f) })
            _m.Lights.Add(LevelLight.NewNode(new Vector3(At(c, r).X, 235, At(c, r).Y), new Vector3(0.72f, 0.82f, 1), 1.5f, 1100));
        for (int i = 0; i < 12; i++)
        {
            var at = new[] { (27.2f, 9.2f), (27.4f, 10.2f), (35.6f, 9.4f), (35.7f, 10.4f), (36.5f, 9.8f), (27.1f, 11.6f), (35.7f, 12.6f), (29.2f, 8.4f), (33.4f, 8.3f), (36.4f, 11.6f), (36.8f, 12.8f), (31.4f, 8.2f) }[i];
            var p = At(at.Item1, at.Item2);
            _m.Stand(new[] { "headst ub a01", "headst ub b01", "headstone d01", "headstone f01", "gravestone c01", "headst ub b04" }[_random.Next(6)], p.X, p.Y, (_random.NextSingle() - 0.5f) * 0.5f, -6, Matrix4x4.CreateRotationZ((_random.NextSingle() - 0.5f) * 0.18f));
            Take(p, 90);
        }
    }
}
