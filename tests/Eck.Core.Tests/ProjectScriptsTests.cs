using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Levels;
using Eck.Core.Projects;
using Xunit.Abstractions;

namespace Eck.Core.Tests;

/// <summary>The project's script library (<see cref="ProjectScripts"/>, ТЗ §13.1 «Scripts/», 0.9.37).</summary>
public class ProjectScriptsTests(ITestOutputHelper output)
{
    [Fact]
    public void Scripts_are_kept_by_name_replaced_with_a_backup_and_removed_into_backups()
    {
        using var t = new TempDir();
        var p = EckProject.Create(t.Sub("p"), "P", null);
        Assert.Empty(ProjectScripts.List(p));

        var s = ProjectScripts.Save(p, "Тема Deeper", "Actor.ActivateTopicN(19, 7, Deeper);");
        Assert.True(File.Exists(Path.Combine(p.Directory, "scripts", "Тема Deeper.txt")));
        Assert.Equal("Actor.ActivateTopicN(19, 7, Deeper);", ProjectScripts.Find(p, "тема deeper")!.Text);
        // the same text again: nothing written, no backup
        ProjectScripts.Save(p, "Тема Deeper", "  Actor.ActivateTopicN(19, 7, Deeper);\r\n");
        Assert.False(Directory.Exists(Path.Combine(p.BackupDirectory, "scripts")));
        // another text: the old one goes to backups first; lines become one line as a trigger keeps it
        ProjectScripts.Save(p, "Тема Deeper", "Actor.ActivateTopicN(19, 7, Deeper);\r\nCheckpointSave(1);");
        Assert.Equal("Actor.ActivateTopicN(19, 7, Deeper); CheckpointSave(1);", ProjectScripts.Find(p, "Тема Deeper")!.Text);
        Assert.Single(Directory.GetFiles(Path.Combine(p.BackupDirectory, "scripts")));
        ProjectScripts.Save(p, "save", "CheckpointSave(1);");
        Assert.Equal(["save", "Тема Deeper"], ProjectScripts.List(p).Select(x => x.Name));

        // names and texts a trigger cannot take
        foreach (var bad in new[] { "", " x", "a/b", "a.b", new string('a', 41) })
            Assert.Throws<ArgumentException>(() => ProjectScripts.Save(p, bad, "CheckpointSave(1);"));
        Assert.Throws<ArgumentException>(() => ProjectScripts.Save(p, "x", "Сохранить();"));
        Assert.Throws<ArgumentException>(() => ProjectScripts.Save(p, "x", " \r\n "));

        Assert.True(ProjectScripts.Remove(p, "SAVE"));
        Assert.Null(ProjectScripts.Find(p, "save"));
        Assert.False(ProjectScripts.Remove(p, "save"));
        Assert.Equal(2, Directory.GetFiles(Path.Combine(p.BackupDirectory, "scripts")).Length);
        var history = p.History();
        foreach (var line in history)
            output.WriteLine(line);
        Assert.Contains(history, l => l.Contains("Скрипт «Тема Deeper» сохранён"));
        Assert.Contains(history, l => l.Contains("Скрипт «Тема Deeper» изменён"));
        Assert.Contains(history, l => l.Contains("Скрипт «save» убран"));
        Assert.True(ProjectScripts.IsValidName("Тема_1-a b") && !ProjectScripts.IsValidName("x "));
    }

    [SkippableFact]
    public void The_check_and_the_uses_read_the_project_s_levels()
    {
        using var game = GameData.Open(RealGame.Require());
        using var t = new TempDir();
        var p = EckProject.Create(t.Sub("p"), "P", game.Install);
        const string topic = "Actor.ActivateTopicN(19, 7, Deeper);";
        ProjectScripts.Save(p, "deeper", topic);
        ProjectScripts.Save(p, "golem", "Summon(Golem);");
        Assert.Empty(ProjectScripts.Uses(p, topic));

        // a zone with the library's text in exanima01 of the project
        var doc = new LevelDocument(StoryStart.Level, game.Read(StoryStart.Level));
        var (name, zone) = TriggerTemplates.Preset(TriggerKind.Script);
        doc.AddTemplateInstance(TriggerTemplates.Record(name, zone with { Script = topic }), TriggerTemplates.IndexKind,
                                Matrix4x4.CreateTranslation(StoryStart.Player + new Vector3(0, 100, 0)), "Зона");
        p.SaveLevel(StoryStart.Level, doc.Write(), 1);
        var uses = ProjectScripts.Uses(p, " " + topic + " ");
        Assert.Equal([("exanima01", "Zone")], uses.Select(u => (u.Level, u.Trigger)));

        var r = ProjectCheck.Run(game, p);
        foreach (var i in r.Ordered.Where(i => i.Where.StartsWith("Скрипт")))
            output.WriteLine(i.ToString());
        Assert.Contains(r.Issues, i => i is { Severity: CheckSeverity.Warning, Where: "Скрипт «golem»" } && i.Text.Contains("Summon"));
        Assert.DoesNotContain(r.Issues, i => i.Where == "Скрипт «deeper»");
        Assert.Contains(r.Issues, i => i is { Severity: CheckSeverity.Info, Where: "Скрипты проекта" } && i.Text == "2 скрипта в папке scripts, в триггерах уровней проекта стоят 1");
    }
}
