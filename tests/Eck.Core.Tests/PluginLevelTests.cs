using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Levels;
using Eck.Core.Plugins;
using Eck.Core.Projects;
using Xunit.Abstractions;

namespace Eck.Core.Tests;

/// <summary>A plugin changing the level being edited (API 2, 0.9.29): one edit, taken back when the plugin throws.</summary>
public sealed class PluginLevelTests(ITestOutputHelper output)
{
    [SkippableFact]
    public void A_plugins_edit_is_one_undo_step_and_a_failing_plugin_leaves_the_level_as_it_was()
    {
        using var game = GameData.Open(RealGame.Require());
        var doc = new LevelDocument(StoryStart.Level, game.Read(StoryStart.Level));
        var picked = PluginLevels.Records(doc, "object:3, object:7;placement:2");
        Assert.Equal([doc.Instances[3], doc.Instances[7], doc.Placements.ElementAt(2)], picked);
        Assert.Throws<ArgumentException>(() => PluginLevels.Records(doc, "object:999999"));
        Assert.Throws<ArgumentException>(() => PluginLevels.Records(doc, "door:1"));
        Assert.Throws<ArgumentException>(() => PluginLevels.Records(doc, "object"));
        var level = new PluginLevel(doc, picked);
        Assert.Equal(doc.Placements.Count() + doc.Instances.Count + doc.Creatures.Count + doc.Lights.Count, level.Records.Count());
        Assert.StartsWith("объект №3", level.NameOf(picked[0]));

        // two moves → one edit; Ctrl+Z takes both back
        var before = picked.Select(LevelDocument.MatrixOf).ToList();
        bool changed = level.Edit("поднять", d =>
        {
            foreach (var r in picked.Take(2))
            {
                var m = LevelDocument.MatrixOf(r);
                m.Translation += new Vector3(0, 50, 0);
                d.Move(r, m);
            }
        });
        Assert.True(changed);
        Assert.Equal(1, doc.Edits);
        Assert.Equal("поднять", doc.UndoText);
        Assert.Equal(before[0].Translation.Y + 50, LevelDocument.MatrixOf(picked[0]).Translation.Y);
        doc.Undo();
        Assert.Equal(before[0], LevelDocument.MatrixOf(picked[0]));
        Assert.Equal(before[1], LevelDocument.MatrixOf(picked[1]));

        // a plugin that throws in the middle: what it changed is taken back, the exception goes on
        int edits = doc.Edits, count = doc.Instances.Count;
        var ex = Assert.Throws<InvalidOperationException>(() => level.Edit("сломаться", d =>
        {
            d.Remove(picked[0]);
            d.Move(picked[1], Matrix4x4.CreateTranslation(1, 2, 3));
            throw new InvalidOperationException("плагин упал");
        }));
        Assert.Equal("плагин упал", ex.Message);
        Assert.Equal(count, doc.Instances.Count);
        Assert.True(doc.Contains(picked[0]));
        Assert.Equal(before[1], LevelDocument.MatrixOf(picked[1]));
        Assert.Equal(edits, doc.Edits);
        // nothing changed → false
        Assert.False(level.Edit("ничего", _ => { }));
    }

    [SkippableFact]
    public void The_cli_way_opens_the_projects_edit_and_saves_what_the_plugin_changed_into_the_project()
    {
        using var game = GameData.Open(RealGame.Require());
        using var t = new TempDir();
        var project = EckProject.Create(t.Sub("proj"), "Проект плагина", null);
        Assert.Equal(new AssetPath("Resource.rpk", "exanima02.rfc"), PluginLevels.SourceOf("exanima02"));
        Assert.Equal(StoryStart.Level, PluginLevels.SourceOf(StoryStart.Level.ToString()));
        Assert.Throws<ArgumentException>(() => PluginLevels.Open(game, project, "нет_такого", out _));

        var doc = PluginLevels.Open(game, project, StoryStart.Level.ToString(), out var from);
        Assert.Equal("игра", from);
        Assert.Contains("не изменил", PluginLevels.Finish(doc, project, out bool saved));
        Assert.False(saved);
        var level = new PluginLevel(doc, PluginLevels.Records(doc, "object:5"));
        var at = LevelDocument.MatrixOf(level.Selection[0]);
        level.Edit("сдвиг", d =>
        {
            var m = at;
            m.Translation += new Vector3(100, 0, 0);
            d.Move(level.Selection[0], m);
        });
        Assert.Contains("укажите --project", PluginLevels.Finish(doc, null, out saved));
        Assert.False(saved);
        var text = PluginLevels.Finish(doc, project, out saved);
        output.WriteLine(text);
        Assert.True(saved);
        Assert.False(doc.Dirty);

        // opened again: the project's edit, with the move
        var again = PluginLevels.Open(game, EckProject.Load(project.Directory), StoryStart.Level.ToString(), out from);
        Assert.StartsWith("правка проекта", from);
        Assert.Equal(at.Translation.X + 100, again.Instances[5].LocalMatrix.Translation.X, 2);
    }
}
