using System.Buffers.Binary;
using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Formats.Rfc;
using Eck.Core.Levels;
using Xunit.Abstractions;

namespace Eck.Core.Tests;

/// <summary>The size of a placement or an object of a level (0.9.5): <see cref="LevelDocument.Scaled"/> and a move to it.</summary>
public sealed class LevelScaleTests(ITestOutputHelper output)
{
    private static Vector3 Row(Matrix4x4 m, int row) => row switch
    {
        0 => new(m.M11, m.M12, m.M13),
        1 => new(m.M21, m.M22, m.M23),
        _ => new(m.M31, m.M32, m.M33),
    };

    [Fact]
    public void Scaling_keeps_the_point_the_turn_and_the_tilt_and_stays_within_the_limits()
    {
        var m = Matrix4x4.CreateRotationX(0.5f) * Matrix4x4.CreateRotationY(0.7f) * Matrix4x4.CreateTranslation(8100, 12.5f, 3920);
        Assert.Equal(1f, LevelDocument.ScaleOf(m), 4);
        var twice = LevelDocument.Scaled(m, 2f);
        Assert.Equal(2f, LevelDocument.ScaleOf(twice), 4);
        Assert.Equal(m.Translation, twice.Translation);
        for (int r = 0; r < 3; r++)
        {
            Assert.Equal(2f, Row(twice, r).Length(), 4);
            Assert.True(Vector3.Distance(Vector3.Normalize(Row(twice, r)), Row(m, r)) < 1e-5f);
        }
        // from a scaled matrix the size is the size against the model's own, not a factor on top
        Assert.Equal(0.5f, LevelDocument.ScaleOf(LevelDocument.Scaled(twice, 0.5f)), 4);
        Assert.Equal(LevelDocument.MaxScale, LevelDocument.ScaleOf(LevelDocument.Scaled(m, 1000f)), 3);
        Assert.Equal(LevelDocument.MinScale, LevelDocument.ScaleOf(LevelDocument.Scaled(m, 0f)), 4);
        Assert.Equal(m, LevelDocument.Scaled(m, float.NaN));
        Assert.True(LevelDocument.CanScale(new RfcPlacement()));
        Assert.True(LevelDocument.CanScale(new RfcObjectInstance()));
        Assert.False(LevelDocument.CanScale(new RfcNode()));
    }

    [Fact]
    public void Scaling_along_one_own_axis_keeps_the_others_the_turn_and_the_point()
    {
        var m = Matrix4x4.CreateScale(1.5f) * Matrix4x4.CreateRotationY(0.7f) * Matrix4x4.CreateTranslation(8100, 12.5f, 3920);
        Assert.Equal(new Vector3(1.5f), LevelDocument.AxisScales(m));
        var tall = LevelDocument.ScaledAlong(m, 1, 3f);
        var a = LevelDocument.AxisScales(tall);
        Assert.Equal(1.5f, a.X, 4);
        Assert.Equal(3f, a.Y, 4);
        Assert.Equal(1.5f, a.Z, 4);
        Assert.Equal(m.Translation, tall.Translation);
        // the rows keep their directions: no skew, the turn stays
        for (int r = 0; r < 3; r++)
        {
            Assert.True(Vector3.Distance(Vector3.Normalize(Row(tall, r)), Vector3.Normalize(Row(m, r))) < 1e-5f);
            for (int q = r + 1; q < 3; q++)
                Assert.True(MathF.Abs(Vector3.Dot(Row(tall, r), Row(tall, q))) < 1e-3f);
        }
        // along X of a turned model: the model's own X, not the level's
        var wide = LevelDocument.ScaledAlong(m, 0, 0.75f);
        Assert.Equal(0.75f, LevelDocument.AxisScales(wide).X, 4);
        Assert.Equal(1.5f, LevelDocument.AxisScales(wide).Y, 4);
        Assert.Equal(LevelDocument.MaxScale, LevelDocument.AxisScales(LevelDocument.ScaledAlong(m, 2, 99f)).Z, 3);
        Assert.Equal(m, LevelDocument.ScaledAlong(m, 3, 2f));
        Assert.Equal(m, LevelDocument.ScaledAlong(m, 0, float.NaN));
        // even scaling of an uneven matrix keeps its proportions
        var even = LevelDocument.Scaled(tall, LevelDocument.ScaleOf(tall) * 2);
        Assert.Equal(2f, LevelDocument.AxisScales(even).Y / LevelDocument.AxisScales(even).X, 3);
    }

    [SkippableFact]
    public void A_door_twice_as_big_takes_its_wing_pose_along_and_undoes_to_the_byte()
    {
        using var game = GameData.Open(RealGame.Require());
        var original = game.Read(StoryStart.Level);
        var doc = new LevelDocument(StoryStart.Level, original);
        var door = doc.Instances.First(i => i.SubChunks.Any(c => c.Type == TestFacilityLevel.PoseChunk));
        var m = door.LocalMatrix;
        static Matrix4x4 Pose(RfcObjectInstance i)
        {
            var data = i.SubChunks.First(c => c.Type == TestFacilityLevel.PoseChunk).Data;
            var f = new float[12];
            for (int k = 0; k < 12; k++)
                f[k] = BinaryPrimitives.ReadSingleLittleEndian(data.AsSpan(20 + k * 4));
            return RfcMatrix.ToMatrix(f);
        }
        var pose = Pose(door);
        doc.Move(door, LevelDocument.Scaled(m, 2f), "Масштаб");
        var after = Pose(door);
        output.WriteLine($"дверь в {m.Translation}: поза в {pose.Translation} → {after.Translation}, размер позы {LevelDocument.ScaleOf(pose):0.000} → {LevelDocument.ScaleOf(after):0.000}");
        Assert.Equal(2f, LevelDocument.ScaleOf(door.LocalMatrix), 3);
        Assert.Equal(m.Translation, door.LocalMatrix.Translation);
        // the wing: twice as far from the door's point, twice as big
        Assert.True(Vector3.Distance(after.Translation - m.Translation, 2f * (pose.Translation - m.Translation)) < 0.05f);
        Assert.Equal(2f * LevelDocument.ScaleOf(pose), LevelDocument.ScaleOf(after), 3);
        doc.Undo();
        Assert.True(doc.Write().AsSpan().SequenceEqual(original));
    }
}
