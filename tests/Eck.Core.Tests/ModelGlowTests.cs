using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Formats.Rdb;
using Eck.Core.Game;
using Eck.Core.Levels;
using Eck.Core.Models;

namespace Eck.Core.Tests;

/// <summary>What the game's lamps, torches and campfires shine with by themselves (0.9.57), and which end of a lamp's handle is «горит».</summary>
public class ModelGlowTests
{
    private static ModelGlow Of(GameData game, string package, string model, out Formats.Rfc.RfcFile file)
    {
        file = game.ReadModel(new AssetPath(package, model));
        return ModelGlow.Of(file, ModelNode.Of(file));
    }

    [SkippableFact]
    public void A_lamp_has_a_light_of_its_own_and_a_handle()
    {
        using var game = GameData.Open(RealGame.Require());
        var glow = Of(game, "Objects.rpk", "USwrALmpS2", out var file);
        var (light, _, on) = Assert.Single(glow.Lamps);
        Assert.Empty(glow.Fires);
        Assert.Null(glow.FireAt);
        Assert.StartsWith("Light ON", file.Nodes.ElementAt(on).Name.Text);
        Assert.True(light.Intensity > 0.5f && light.Range > 300, $"{light.Intensity} {light.Range}");
        var at = Matrix4x4.CreateRotationY(1) * Matrix4x4.CreateTranslation(100, 200, 300);
        Assert.Equal(true, LeverHandle.IsUp(file, at, LeverHandle.Pose(file, at, [], up: true)));
        Assert.Equal(false, LeverHandle.IsUp(file, at, LeverHandle.Pose(file, at, [], up: false)));
        Assert.Null(LeverHandle.IsUp(file, at, []));
    }

    [SkippableFact]
    public void A_torch_burns_as_the_game_builds_it()
    {
        using var game = GameData.Open(RealGame.Require());
        var fire = Assert.Single(Of(game, "Objects.rpk", "TorchA02", out _).Fires);
        Assert.Equal(0.2f, fire.Size);
        Assert.Equal(3.578f, fire.Intensity, 3);
        Assert.InRange(fire.Range, 838f, 839f);
        Assert.Equal(5, fire.Lift);
    }

    [SkippableFact]
    public void A_campfire_burns_by_its_record_as_high_as_it_says()
    {
        using var game = GameData.Open(RealGame.Require());
        var objects = LevelObjects.Globals.Load(game).Database;
        var own = ModelGlow.OperativeFire(objects.Part(585, RdbPart.Operative)); // Fire Medium 01
        Assert.Equal((0.5f, 45f), own);
        var glow = Of(game, "Objects.rpk", "Fire M01", out _);
        Assert.Null(glow.FireAt);
        Assert.Empty(glow.Burning(null));
        var fire = Assert.Single(glow.Burning(own));
        Assert.Equal(new Vector3(0, 45, 0), fire.At);
        Assert.Equal((12 * MathF.Sqrt(0.5f), 50f), (fire.Intensity, fire.Lift));
        Assert.Null(ModelGlow.OperativeFire(objects.Part(1044, RdbPart.Operative))); // a lamp is a lever, not a fire
        Assert.Null(ModelGlow.OperativeFire(null));
    }

    [Theory]
    [InlineData(0.2f, 5)]
    [InlineData(0.35f, 5)]
    [InlineData(0.4f, 40)]
    [InlineData(0.5f, 50)]
    [InlineData(1f, 50)]
    [InlineData(3f, 40)]
    public void The_light_of_a_fire_hangs_by_its_size(float size, float lift) => Assert.Equal(lift, new ModelFire(Vector3.Zero, size, 0).Lift);
}
