using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Formats.Rfc;
using Eck.Core.IO;
using Eck.Core.Levels;
using Xunit.Abstractions;

namespace Eck.Core.Tests;

/// <summary>Lights of a level as records of <see cref="LevelDocument"/>: move, add, copy, remove, colour and strength.</summary>
public sealed class LevelLightEditTests(ITestOutputHelper output)
{
    private static string Order(RfcFile f) => string.Join(" ", f.Chunks.Select(c => c.Type.ToString("X")));

    [SkippableFact]
    public void A_light_added_to_the_start_room_makes_the_nodes_chunk_where_the_game_has_it_and_undoes_to_the_byte()
    {
        using var game = GameData.Open(RealGame.Require());
        var globals = LevelObjects.Globals.Load(game);
        var bytes = StartRoomLevel.Build(game, globals, new StartRoomOptions(Opponent: false)).Write();
        var doc = new LevelDocument(StartRoomLevel.ProjectSource, bytes);
        Assert.Empty(doc.Lights);
        Assert.DoesNotContain(doc.File.Chunks, c => c.Type == RfcChunkTypes.Nodes);

        var at = new Vector3(8700, 250, 3300);
        var light = doc.AddLight(at, new Vector3(1f, 0.12f, 0.08f), 4f, 1500f);
        Assert.Same(light, Assert.Single(doc.Lights));
        // the order of 7 levels of the game: grid, nodes, furniture, object base, environment
        Assert.Equal("3DED 3D000000 3DE10000 DBC0 EC00DC00", Order(doc.File));
        var edited = doc.Write();
        var read = RfcReader.Parse(edited);
        var back = LevelLight.TryRead(Assert.Single(read.Nodes))!;
        Assert.Equal(at, back.Position);
        Assert.Equal(4f, back.Intensity);
        Assert.Equal(1500f, back.Range);
        Assert.True(back.HasRange && back.CastsShadows && back.InGi);
        Assert.Equal(LevelLight.RoundShape, back.Shape);
        Assert.Equal((new Vector3(1f, 0.12f, 0.08f), 4f, 1500f), LevelLight.ValuesOf(read.Nodes.Single()));

        doc.Move(light, Matrix4x4.CreateTranslation(at + new Vector3(-600, 0, 0)));
        doc.SetLight(light, new Vector3(0.1f, 0.3f, 1f), 2f, 900f);
        Assert.Equal(900f, light.Radius);
        var copy = (RfcNode)doc.Duplicate(light, Matrix4x4.CreateTranslation(at + new Vector3(0, 0, 600)));
        Assert.Equal(2, doc.Lights.Count);
        Assert.Equal(LevelLight.ValuesOf(light), LevelLight.ValuesOf(copy));
        doc.Remove(light);
        Assert.Same(copy, Assert.Single(doc.Lights));
        Assert.Equal(5, doc.Edits);

        for (int k = 0; k < 4; k++)
            doc.Undo();
        Assert.True(doc.Write().AsSpan().SequenceEqual(edited));
        doc.Undo();
        Assert.True(doc.Write().AsSpan().SequenceEqual(bytes)); // the nodes chunk is gone again
        for (int k = 0; k < 5; k++)
            doc.Redo();
        Assert.Same(copy, Assert.Single(doc.Lights));
    }

    [SkippableFact]
    public void Removing_a_light_of_exanima01_keeps_every_node_on_its_parent_and_undoes_to_the_byte()
    {
        using var game = GameData.Open(RealGame.Require());
        var original = game.Read(StoryStart.Level);
        var doc = new LevelDocument(StoryStart.Level, original);
        var nodes = doc.File.Nodes.ToList();
        var lights = doc.Lights;
        output.WriteLine($"exanima01: узлов {nodes.Count}, света {lights.Count}, с родителем {nodes.Count(n => n.Parent != 0)}");
        Assert.Equal(195, lights.Count); // of 196: one shares the data of another (a reference) and is not edited
        var parentOf = nodes.Where(n => n.Parent != 0).ToDictionary(n => n, n => nodes[(int)n.Parent - 1], ReferenceEqualityComparer.Instance);
        var refOf = nodes.Where(n => n.Ref != 0).ToDictionary(n => n, n => nodes[(int)n.Ref - 1], ReferenceEqualityComparer.Instance);
        Assert.NotEmpty(parentOf);
        Assert.NotEmpty(refOf);
        var shared = (RfcNode)refOf.Keys.First(k => ((RfcNode)k).ChunkType == RfcChunkTypes.NodeLight);
        Assert.NotNull(LevelLight.TryRead(shared, nodes)); // shown with the data it points at
        Assert.Throws<InvalidOperationException>(() => doc.Remove(refOf[shared])); // its data's owner stays

        var first = lights[0]; // the strong light over the story start (intensity 60)
        Assert.Equal(60f, LevelLight.ValuesOf(first).Intensity);
        doc.Remove(first);
        doc.Remove(lights[150]);
        var after = doc.File.Nodes.ToList();
        Assert.Equal(nodes.Count - 2, after.Count);
        foreach (var (child, parent) in parentOf)
            Assert.Same(parent, after[(int)((RfcNode)child).Parent - 1]);
        foreach (var (user, owner) in refOf)
            Assert.Same(owner, after[(int)((RfcNode)user).Ref - 1]);
        var moved = lights[1];
        doc.Move(moved, moved.LocalMatrix * Matrix4x4.CreateTranslation(300, 0, 0));
        var (srgb, intensity, range) = LevelLight.ValuesOf(moved);
        doc.SetLight(moved, srgb, intensity * 2, range);
        var edited = RfcReader.Parse(doc.Write());
        Assert.Equal(nodes.Count - 2, edited.Nodes.Count());
        Assert.Equal(intensity * 2, LevelLight.ValuesOf(edited.Nodes.First()).Intensity);

        while (doc.CanUndo)
            doc.Undo();
        Assert.True(doc.Write().AsSpan().SequenceEqual(original));
    }

    [SkippableFact]
    public void The_last_light_removed_takes_the_nodes_chunk_out_and_a_node_with_children_is_not_removed()
    {
        using var game = GameData.Open(RealGame.Require());
        var path = new AssetPath("Resource.rpk", "arena2.rfc");
        var original = game.Read(path);
        var doc = new LevelDocument(path, original);
        Assert.Equal(2, doc.Lights.Count);
        foreach (var l in doc.Lights.ToList())
            doc.Remove(l);
        Assert.Empty(doc.Lights);
        Assert.DoesNotContain(doc.File.Chunks, c => c.Type == RfcChunkTypes.Nodes);
        var light = doc.AddLight(new Vector3(0, 300, 0));
        Assert.Same(light, Assert.Single(doc.Lights));
        while (doc.CanUndo)
            doc.Undo();
        Assert.True(doc.Write().AsSpan().SequenceEqual(original));

        // a node something hangs on stays (its children would lose their place)
        var parent = doc.Lights[0];
        var child = new RfcNode { ChunkType = RfcChunkTypes.NodeLight, Name = Name16.From("child"), Parent = 1 };
        doc.File.Chunks.OfType<RfcNodesChunk>().Single().Nodes.Add(child);
        Assert.Throws<InvalidOperationException>(() => doc.Remove(parent));
        Assert.Throws<ArgumentException>(() => doc.SetLight(doc.Lights[1], Vector3.One, -1f, 100f));
    }
}
