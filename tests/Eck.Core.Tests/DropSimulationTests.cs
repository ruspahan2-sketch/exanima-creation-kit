using System.Diagnostics;
using System.Numerics;
using Eck.Core.Formats.Rfc;
using Eck.Core.Formats.Rpk;
using Eck.Core.Physics;
using Xunit;
using Xunit.Abstractions;

namespace Eck.Core.Tests;

/// <summary>The kit's own approximate drop (ТЗ §10.2): a rigid body of collision spheres onto triangles.</summary>
public class DropSimulationTests(ITestOutputHelper output)
{
    /// <summary>A floor of two triangles at height y, from −size to size on x and z.</summary>
    private static List<DropTriangle> Floor(float y = 0, float size = 500) =>
    [
        new(new Vector3(-size, y, -size), new Vector3(size, y, -size), new Vector3(size, y, size)),
        new(new Vector3(-size, y, -size), new Vector3(size, y, size), new Vector3(-size, y, size)),
    ];

    [Fact]
    public void A_ball_falls_and_rests_on_the_floor()
    {
        var body = new DropBody([new CollisionSphere(Vector3.Zero, 10)], Vector3.Zero, Matrix4x4.CreateTranslation(0, 100, 0));
        var r = DropSimulation.Run(body, Floor());
        Assert.True(r.Settled, $"не лёг за {r.Seconds:0.00} с");
        Assert.True(r.Supported);
        Assert.InRange(r.Final.Translation.Y, 9f, 10.5f);
        Assert.InRange(r.Fell, 89.5f, 91f);
        Assert.InRange(MathF.Abs(r.Final.Translation.X) + MathF.Abs(r.Final.Translation.Z), 0f, 0.5f);
        Assert.True(r.Frames.Count > 10);
        Assert.Equal(body.Start, r.Frames[0]);
        Assert.Equal(r.Final, r.Frames[^1]);
    }

    [Fact]
    public void A_tilted_stick_falls_over_and_lies_flat()
    {
        // three balls along x, the centre of mass in the middle; it starts turned 40° about z, 60 cm up
        var spheres = new[] { new CollisionSphere(new Vector3(-30, 0, 0), 5), new CollisionSphere(Vector3.Zero, 5), new CollisionSphere(new Vector3(30, 0, 0), 5) };
        var start = Matrix4x4.CreateRotationZ(40 * MathF.PI / 180) * Matrix4x4.CreateTranslation(0, 60, 0);
        var r = DropSimulation.Run(new DropBody(spheres, Vector3.Zero, start), Floor());
        Assert.True(r.Settled, $"не лёг за {r.Seconds:0.00} с");
        foreach (var s in spheres)
        {
            var c = Vector3.Transform(s.Centre, r.Final);
            Assert.InRange(c.Y, 4f, 6.5f);
        }
    }

    [Fact]
    public void The_scale_of_the_record_scales_the_spheres()
    {
        var start = Matrix4x4.CreateScale(2) * Matrix4x4.CreateTranslation(10, 80, -20);
        var r = DropSimulation.Run(new DropBody([new CollisionSphere(Vector3.Zero, 10)], Vector3.Zero, start), Floor());
        Assert.True(r.Settled);
        Assert.InRange(r.Final.Translation.Y, 19f, 20.5f);
        Assert.InRange(LevelScale(r.Final), 1.99f, 2.01f);
    }

    [Fact]
    public void Nothing_below_means_a_fall_without_end()
    {
        var r = DropSimulation.Run(new DropBody([new CollisionSphere(Vector3.Zero, 10)], Vector3.Zero, Matrix4x4.CreateTranslation(0, 100, 0)), Floor(0, 50).Select(t =>
            new DropTriangle(t.A + new Vector3(1000, 0, 0), t.B + new Vector3(1000, 0, 0), t.C + new Vector3(1000, 0, 0))).ToList());
        Assert.False(r.Settled);
        Assert.False(r.Supported);
        Assert.True(r.Fell >= DropSimulation.MaxFall);
    }

    [Fact]
    public void A_ball_on_a_fixed_ball_rolls_off_and_rests_beside_it()
    {
        var fixedBall = (new Vector3(0, 20, 0), 20f);
        var body = new DropBody([new CollisionSphere(Vector3.Zero, 10)], Vector3.Zero, Matrix4x4.CreateTranslation(3, 100, 0));
        var r = DropSimulation.Run(body, Floor(), [fixedBall]);
        var c = r.Final.Translation;
        Assert.InRange(c.Y, 9f, 10.5f);
        Assert.True(Vector3.Distance(c, fixedBall.Item1) >= 29f, $"внутри неподвижного шара: {c}");
    }

    [Fact]
    public void A_box_on_a_slope_with_friction_stays()
    {
        // a flat body of four balls on a 15° slope: the friction (0.6 > tan 15°) holds it
        var spheres = new[]
        {
            new CollisionSphere(new Vector3(-20, 0, -20), 4), new CollisionSphere(new Vector3(20, 0, -20), 4),
            new CollisionSphere(new Vector3(-20, 0, 20), 4), new CollisionSphere(new Vector3(20, 0, 20), 4),
        };
        var tilt = Matrix4x4.CreateRotationZ(15 * MathF.PI / 180);
        var slope = Floor().Select(t => new DropTriangle(Vector3.Transform(t.A, tilt), Vector3.Transform(t.B, tilt), Vector3.Transform(t.C, tilt))).ToList();
        var start = tilt * Matrix4x4.CreateTranslation(0, 10, 0);
        var r = DropSimulation.Run(new DropBody(spheres, Vector3.Zero, start), slope);
        Assert.True(r.Settled, $"не лёг за {r.Seconds:0.00} с");
        Assert.InRange(Vector3.Distance(r.Final.Translation, Vector3.Zero), 0f, 8f);
    }

    [Fact]
    public void Closest_point_of_a_triangle()
    {
        var a = Vector3.Zero;
        var b = new Vector3(10, 0, 0);
        var c = new Vector3(0, 0, 10);
        Assert.True(Vector3.Distance(new Vector3(2, 0, 2), DropSimulation.Closest(new Vector3(2, 5, 2), a, b, c)) < 1e-4f);
        Assert.Equal(a, DropSimulation.Closest(new Vector3(-3, 1, -3), a, b, c));
        Assert.Equal(new Vector3(5, 0, 0), DropSimulation.Closest(new Vector3(5, 1, -4), a, b, c));
        var onHyp = DropSimulation.Closest(new Vector3(10, 0, 10), a, b, c);
        Assert.True(Vector3.Distance(onHyp, new Vector3(5, 0, 5)) < 1e-4f);
    }

    [SkippableFact]
    public void Game_items_dropped_on_a_floor_lie_on_it()
    {
        var install = RealGame.Require();
        using var archive = RpkArchive.Open(Path.Combine(install.Directory, "Objects.rpk"));
        int dropped = 0, settled = 0, hung = 0;
        var clock = Stopwatch.StartNew();
        var worst = (Name: "", Gap: 0f);
        var floor = Floor(0, 2000);
        foreach (var e in archive.Entries.Take(500))
        {
            if (e.Size < 64 || !RfcReader.LooksLikeRfc(archive.ReadHead(e, 16)))
                continue;
            var model = PhysicsModel.Read(archive.Read(e));
            if (!model.HasBody)
                continue;
            // 80 cm above the floor, turned a little so it does not land on a flat face by chance
            var start0 = Matrix4x4.CreateRotationX(0.3f) * Matrix4x4.CreateRotationZ(0.2f);
            var probe = DropSimulation.BodyOf(model.Parts.Select(p => (p.Body, p.NodeToModel)), start0, out _);
            if (probe == null)
            {
                hung++;
                continue;
            }
            float low = probe.Spheres.Min(s => Vector3.Transform(s.Centre, start0).Y - s.Radius);
            var start = start0 * Matrix4x4.CreateTranslation(0, 80 - low, 0);
            var body = probe with { Start = start };
            var r = DropSimulation.Run(body, floor);
            dropped++;
            Assert.True(r.Supported, $"{e.Name}: не коснулся пола");
            float bottom = body.Spheres.Min(s => Vector3.Transform(s.Centre, r.Final).Y - s.Radius * LevelScale(r.Final));
            if (r.Settled)
                settled++;
            if (MathF.Abs(bottom) > MathF.Abs(worst.Gap))
                worst = (e.Name, bottom);
            Assert.InRange(bottom, -1.5f, 1.5f);
        }
        output.WriteLine($"уронено {dropped} моделей (на связях {hung}), легли {settled}, за {clock.ElapsedMilliseconds} мс; хуже всех «{worst.Name}» {worst.Gap:0.00} см");
        Assert.True(dropped > 100);
        Assert.True(settled >= dropped * 0.95, $"легли {settled} из {dropped}");
    }

    private static float LevelScale(Matrix4x4 m) => new Vector3(m.M11, m.M12, m.M13).Length();
}
