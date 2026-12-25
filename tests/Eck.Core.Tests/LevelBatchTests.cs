using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Formats.Rfc;
using Eck.Core.Levels;

namespace Eck.Core.Tests;

/// <summary>Edits of many records as one step of the history (<see cref="LevelDocument.Batch"/>, 0.9.6: a selection of many).</summary>
public sealed class LevelBatchTests
{
    [SkippableFact]
    public void Edits_made_as_one_undo_and_redo_as_one_and_a_refused_edit_keeps_those_before_it()
    {
        using var game = GameData.Open(RealGame.Require());
        var original = game.Read(StoryStart.Level);
        var doc = new LevelDocument(StoryStart.Level, original);
        var a = doc.Placements.First();
        var b = doc.Placements.Skip(1).First();
        var c = doc.Instances.First(i => i.SubChunks.Count == 0);
        var light = doc.Lights[3];
        int published = 0;
        doc.Changed += changes => published += changes.Count;
        var step = Matrix4x4.CreateTranslation(100, 0, 0);

        doc.Batch("Передвинуть: 4 объекта", () =>
        {
            doc.Move(a, a.LocalMatrix * step);
            doc.Move(b, b.LocalMatrix * step);
            doc.Move(light, light.LocalMatrix * step);
            doc.Remove(c);
        });
        Assert.Equal(1, doc.Edits);
        Assert.Equal("Передвинуть: 4 объекта", doc.UndoText);
        Assert.Equal(4, published);
        Assert.False(doc.Contains(c));
        var after = doc.Write();

        doc.Undo();
        Assert.True(doc.Write().AsSpan().SequenceEqual(original));
        Assert.True(doc.Contains(c));
        Assert.Equal(8, published);
        doc.Redo();
        Assert.True(doc.Write().AsSpan().SequenceEqual(after));
        doc.Undo();

        // a batch inside a batch is part of it; an edit refused inside leaves the ones before it in the step
        Assert.Throws<ArgumentException>(() => doc.Batch("Передвинуть: 2 объекта", () =>
        {
            doc.Batch("внутри", () => doc.Move(a, a.LocalMatrix * step));
            doc.Move(new RfcPlacement(), Matrix4x4.Identity);
        }));
        Assert.Equal(1, doc.Edits);
        Assert.Equal("Передвинуть: 2 объекта", doc.UndoText);
        doc.Undo();
        Assert.True(doc.Write().AsSpan().SequenceEqual(original));
        Assert.False(doc.Dirty);
        // nothing made: no step
        doc.Batch("ничего", () => { });
        Assert.Equal(0, doc.Edits);
    }
}
