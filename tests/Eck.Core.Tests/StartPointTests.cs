using System.Buffers.Binary;
using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Formats.Rfc;
using Eck.Core.Game;
using Eck.Core.Levels;
using Eck.Core.Playtest;
using Xunit.Abstractions;

namespace Eck.Core.Tests;

/// <summary>«Начать в открытом уровне» (<see cref="StartPoint"/>): the new game's start point in the copy's exe.</summary>
public class StartPointTests(ITestOutputHelper output)
{
    [SkippableFact]
    public void Start_point_patches_fit_the_game_exe_also_after_the_quick_start()
    {
        var install = RealGame.Require();
        var exe = File.ReadAllBytes(Path.Combine(install.Directory, GameInstall.ExeName));
        var at = new Vector3(1234.5f, 300f, -2500f);
        var patches = StartPoint.Patches(at, torch: true);
        Assert.Null(ExePatching.Check(exe, patches));
        var quick = (byte[])exe.Clone();
        foreach (var q in QuickStart.Patches)
            q.Patched.CopyTo(quick, q.Offset);
        Assert.Null(ExePatching.Check(quick, patches));
        // the quick start does not touch these bytes
        Assert.All(patches, p => Assert.DoesNotContain(QuickStart.Patches, q => q.Offset < p.Offset + p.Original.Length && p.Offset < q.Offset + q.Original.Length));

        foreach (var p in patches)
            p.Patched.CopyTo(quick, p.Offset);
        float F(long o) => BinaryPrimitives.ReadSingleLittleEndian(quick.AsSpan((int)o));
        Assert.Equal(at.X + 100, F(StartPoint.MatrixX));
        Assert.Equal(at.Z, F(StartPoint.MatrixZ));
        Assert.Equal(at.Y + 25, F(StartPoint.Height));
        var torch = at + (StoryStart.Torch - StoryStart.Player);
        Assert.Equal(torch.X, F(StartPoint.TorchX));
        Assert.Equal(torch.Y, F(StartPoint.TorchY), 3);
        Assert.Equal(torch.Z, F(StartPoint.TorchZ));
        Assert.Equal(new byte[] { 0x0f, 0x1f, 0x44, 0x00, 0x00 }, quick.AsSpan((int)StartPoint.DerrinCall, 5).ToArray());
        Assert.Equal(0xe8, quick[StartPoint.TorchCall]);   // the torch is still made, at the new place
        Assert.Null(ExePatching.Check(quick, patches));    // a copy already changed is accepted again

        // without the torch: its call is gone, its place is not changed
        var noTorch = StartPoint.Patches(at, torch: false);
        Assert.Null(ExePatching.Check(exe, noTorch));
        Assert.Contains(noTorch, p => p.Offset == StartPoint.TorchCall);
        Assert.DoesNotContain(noTorch, p => p.Offset == StartPoint.TorchX);
        Assert.Throws<ArgumentException>(() => StartPoint.Patches(new Vector3(float.NaN, 0, 0), true));
    }

    [SkippableFact]
    public void A_level_goes_in_place_of_the_first_with_its_terrain()
    {
        using var game = GameData.Open(RealGame.Require());
        var globals = LevelObjects.Globals.Load(game);
        var level = new AssetPath("Resource.rpk", "exanima02.rfc");
        var data = game.Read(level);
        var built = StartPoint.InPlaceOfFirst(game, level, data, "test");
        Assert.Equal(StoryStart.Level, built[0].Target);
        Assert.Same(data, built[0].Data);
        bool hasTerrain = game.FindEntry(new AssetPath("Resource.rpk", "exanima02.rft")) != null;
        output.WriteLine($"exanima02.rft: {hasTerrain}; built: {string.Join(", ", built.Select(b => b.Target + " -" + string.Join("/", b.RemoveEntries)))}");
        if (hasTerrain)
        {
            Assert.Equal(StoryStart.Terrain, built[1].Target);
            Assert.Empty(built[0].RemoveEntries);
        }
        else
            Assert.Equal([StoryStart.Terrain.Entry], built[0].RemoveEntries);
        // the overrides put both into one rebuilt Resource.rpk
        Assert.Single(LevelPlaytest.Overrides(built));

        // an arena has its own TorchA02: no start torch there; exanima02 has none
        var arena = LevelObjects.Read(RfcReader.Parse(game.Read(new AssetPath("Resource.rpk", "arena3.rfc"))), globals);
        Assert.True(StartPoint.HasStartTorchModel(arena));
        var two = LevelObjects.Read(RfcReader.Parse(data), globals);
        Assert.False(StartPoint.HasStartTorchModel(two));
        // where a player from exanima01 arrives in exanima02 (the point for a check in the game)
        foreach (var p in TriggerTemplates.Places(RfcReader.Parse(data)).Where(p => p.Kind == TriggerKind.Arrival))
            output.WriteLine($"arrival «{p.Name}» b={p.Trigger.B} a={p.Trigger.A} at {p.Position}");

        // exanima01 itself: no terrain change
        var first = StartPoint.InPlaceOfFirst(game, StoryStart.Level, game.Read(StoryStart.Level), "test");
        Assert.Single(first);
        Assert.Empty(first[0].RemoveEntries);
    }
}
