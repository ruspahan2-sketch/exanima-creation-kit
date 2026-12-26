using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;
using Eck.Core.Levels;

namespace Eck.Core.Tests;

/// <summary>The haze of the open air, the sky and the look into the water (0.9.78): one text and one set of numbers for the editor's free camera and for the module in the game.</summary>
public class OpenAirTests
{
    private static readonly SkyLight Noon = new(Vector3.Normalize(new Vector3(0.2f, 0.9f, 0.1f)), new Vector3(3, 2.8f, 2.4f), new Vector3(0.10f, 0.11f, 0.13f), new Vector3(0.12f, 0.16f, 0.24f), new Vector3(0.30f, 0.35f, 0.42f),
        new Vector3(0.42f, 0.42f, 0.40f), 200, 0, 0);

    private static OpenAir At(float height, float far = 20_100, bool on = true, float sea = OpenAir.NoSea, float hour = 12) =>
        OpenAir.Of(Noon, new LevelSky { Hour = hour, Clouds = 0.4f, Fog = 200 }, new Vector3(0, height, 0), on, sea, far, 5);

    [Fact]
    public void Along_the_ground_little_is_left_where_the_weather_ends_the_sight_and_from_above_one_sees_farther()
    {
        var low = At(170);
        Assert.Equal(1, low.Left(new Vector3(0, 100, 800)), 0.001f);
        // (what stands near is clear, the haze thickens on the way, and at the number of the weather a thing is as good as gone)
        float half = low.Left(new Vector3(0, 100, 6000)), end = low.Left(new Vector3(0, 100, 20_100));
        Assert.InRange(half, 0.35f, 0.50f);
        Assert.InRange(end, 0.02f, 0.06f);
        Assert.InRange(low.Left(new Vector3(0, 100, low.Gone(170))), 0.005f, 0.02f);
        // a tower stands out of it
        Assert.True(low.Left(new Vector3(0, 3000, 9000)) > 1.2f * low.Left(new Vector3(0, 0, 9000)));
        // from high above the same way lies through thin air
        var high = At(10_000);
        Assert.True(high.Left(new Vector3(0, 0, 17_400)) > 2.5f * low.Left(new Vector3(0, 170, 20_070)));
        Assert.True(high.Gone(10_000) > 3 * low.Gone(170));
        Assert.InRange(high.Left(Vector3.Normalize(new Vector3(0, -10_000, MathF.Sqrt(high.Gone(10_000) * high.Gone(10_000) - 1e8f))) * high.Gone(10_000) + new Vector3(0, 10_000, 0)), 0.005f, 0.03f);
    }

    [Fact]
    public void It_lies_on_the_sea_where_there_is_one_and_the_games_own_camera_has_none()
    {
        Assert.Equal(0, At(170).Shine.W);
        Assert.True(At(170).Sun.W < -1e8f);
        var sea = At(170, sea: -23);
        Assert.Equal((-23f, -23f), (sea.Sun.W, sea.Shine.W));
        Assert.Equal((0f, 1f), (At(170, on: false).Eye.W, At(170, on: false).More.Y));
        Assert.Equal((0f, 1f), (At(170).Light.W, At(170, hour: 1).Light.W));
        // (the ground of the level, less a cell at its edge: no sea is seen through a hole in it)
        Assert.Equal((0f, 0f), (sea.More.Z, sea.More.W));
        var land = OpenAir.Of(Noon, new LevelSky { Hour = 12 }, Vector3.Zero, true, -23, 20_100, 5, new Vector2(14_400, 400)).More;
        Assert.Equal((13_800f, 0f), (land.Z, land.W));
        // (by night the moon hardly lights the haze)
        Assert.True(At(170, hour: 1).Shine.X < 0.3f * At(170).Shine.X);
    }

    [Fact]
    public void An_eye_in_the_water_sees_nothing_but_the_water()
    {
        var over = At(-250, sea: -6);
        // over the sheet, on dry ground and in a cellar under the bottom nothing changes; the game's own camera has none of it
        Assert.Equal(over, over.InWater(null));
        Assert.Equal(At(20, sea: -6), At(20, sea: -6).InWater((-6, -400, true)));
        Assert.Equal(over, over.InWater((-6, -200, true)));
        Assert.Equal(0, At(-250, on: false, sea: -6).InWater((-6, -400, true)).Eye.W);
        var sea = over.InWater((-6, -400, true));
        Assert.Equal((OpenAir.Wet, OpenAir.NoSea, -6f), (sea.Eye.W, sea.Sun.W, sea.Shine.W));
        // a man at arm's length is clear, at ten metres half gone, at forty there is nothing
        Assert.InRange(sea.Left(new Vector3(0, -250, 150)), 0.9f, 1f);
        Assert.InRange(sea.Left(new Vector3(0, -250, 1000)), 0.4f, 0.6f);
        Assert.InRange(sea.Left(new Vector3(0, -250, 4000)), 0f, 0.06f);
        // the same upwards: it does not thin out, no sky is seen through it (eckSkyLeft)
        Assert.Equal(sea.Left(new Vector3(0, -250, 1000)), sea.Left(new Vector3(0, 750, 0)), 0.001f);
        Assert.True(MathF.Exp(-1 / sea.Towards.W * sea.Away.W) < 1e-6f);
        // lighter upwards; a sea is blue-green, a pool is not
        Assert.True(sea.Towards.Y > 3 * sea.Away.Y && sea.Away.Z > sea.Away.Y && sea.Away.Y > 3 * sea.Away.X);
        var pool = over.InWater((-6, -400, false));
        Assert.True(pool.Away.Y > pool.Away.Z && pool.Away.X > sea.Away.X);
        // by night it is dark in there
        Assert.True(At(-250, sea: -6, hour: 1).InWater((-6, -400, true)).Away.Y <= sea.Away.Y);
    }

    [SkippableFact]
    public void The_editor_and_the_module_have_the_same_words_and_the_same_numbers()
    {
        // the module that is shipped was built of the texts that are shipped
        using (var from = typeof(OpenAir).Assembly.GetManifestResourceStream("eck_runtime.dll")!)
        {
            var dll = new byte[from.Length];
            from.ReadExactly(dll);
            foreach (var name in new[] { "Air.glsl", "Sky.glsl", "Deep.glsl", "Hair.glsl" })
            {
                using var text = typeof(OpenAir).Assembly.GetManifestResourceStream(name)!;
                var bytes = new byte[text.Length];
                text.ReadExactly(bytes);
                Assert.True(dll.AsSpan().IndexOf(bytes) >= 0, $"в модуле другой {name}: его надо собрать заново (src/Eck.Runtime/build.bat)");
            }
        }
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "src", "Eck.Runtime", "eck_air.c")))
            root = root.Parent;
        Skip.If(root == null, "исходников модуля рядом нет");
        string Read(string name) => File.ReadAllText(Path.Combine(root!.FullName, "src", "Eck.Runtime", name));
        string air = Read("eck_air.c"), deep = Read("eck_deep.c");
        float Of(string name) => float.Parse(Regex.Match(air, $@"#define {name} ([0-9.]+(?:e-?[0-9]+)?)f?").Groups[1].Value, CultureInfo.InvariantCulture);
        Assert.Equal((OpenAir.Thick, OpenAir.Clear, OpenAir.LeftAtItsEnd, OpenAir.AsLight, OpenAir.Rim), (Of("THICK"), Of("CLEAR"), Of("LEFT_AT_ITS_END"), Of("AS_LIGHT"), Of("RIM")));
        Assert.Equal((OpenAir.Wet, OpenAir.WaterSight, OpenAir.WaterClear, OpenAir.WaterThin, OpenAir.Down, OpenAir.Upwards),
            (Of("IN_WATER"), Of("WATER_SIGHT"), Of("WATER_CLEAR"), Of("WATER_THIN"), Of("DOWN"), Of("UPWARDS")));
        foreach (var colour in new[] { "Sea[3] = {0.030f, 0.135f, 0.175f}", "Pool[3] = {0.070f, 0.105f, 0.075f}", "White[3] = {0.10f, 0.16f, 0.15f}" })
            Assert.Contains(colour, air);
        var block = Regex.Match(air, "uniform EckAir \\{ vec4 ([^;]+);").Groups[1].Value;
        Assert.StartsWith(OpenAir.Names, block);
        // what the texts ask for somebody gives
        foreach (Match m in Regex.Matches(WaterMap.Plain(OpenAir.HazeText + OpenAir.SkyText), @"\beck(Eye|Sun|Away|Towards|Shine|Ends|Light|Above|More|Up|Side)\b"))
            Assert.Contains(m.Value, OpenAir.Names);
        foreach (var name in new[] { "eckDeepTex", "eckBackTex", "eckAt", "eckLens", "eckAxes", "eckZ", "eckFrom" })
        {
            Assert.Contains(name, WaterMap.Plain(OpenAir.DeepText));
            Assert.Contains(name, deep);
        }
        // and the module knows the sheets by what the kit has written into their material: an opacity that falls by 0.02, five times as steep
        var record = GroundWater.Material().Record;
        Assert.Equal(0x800u, BinaryPrimitives.ReadUInt32LittleEndian(record.AsSpan(0x48)) & 0x800);
        Assert.Equal((0.02f, 5f), (BinaryPrimitives.ReadSingleLittleEndian(record.AsSpan(0x64)), BinaryPrimitives.ReadSingleLittleEndian(record.AsSpan(0x68))));
        Assert.Contains("abs(abs(OpcFll.y) - 9.0) < 0.01 && abs(OpcFll.z - 0.02004) < 0.0004", deep);
    }
}
