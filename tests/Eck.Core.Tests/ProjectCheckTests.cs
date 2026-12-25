using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Formats.Rfc;
using Eck.Core.Levels;
using Eck.Core.Projects;
using Xunit.Abstractions;

namespace Eck.Core.Tests;

/// <summary>«Проект → Проверить проект» (<see cref="ProjectCheck"/>, ТЗ §13.2).</summary>
public class ProjectCheckTests(ITestOutputHelper output)
{
    [Fact]
    public void Memory_bits_are_read_from_hex_scripts()
    {
        Assert.Equal(0x80u, ProjectCheck.MemoryBit("GameEvent(C00080);"));
        Assert.Equal(0x10u, ProjectCheck.MemoryBit(" gameevent(c00010) "));
        Assert.Null(ProjectCheck.MemoryBit("CheckpointSave(1);"));
        Assert.Null(ProjectCheck.MemoryBit("GameEvent(Cxyz);"));
    }

    [SkippableFact]
    public void Unchanged_game_levels_give_no_problems()
    {
        using var game = GameData.Open(RealGame.Require());
        using var t = new TempDir();
        var p = EckProject.Create(t.Sub("p"), "P", game.Install);
        int n = 0;
        foreach (var level in LevelScene.FindLevels(game))
        {
            p.SaveLevel(level, game.Read(level), 0);
            n++;
        }
        var started = DateTime.UtcNow;
        var r = ProjectCheck.Run(game, p);
        foreach (var i in r.Ordered.Where(i => i.Severity != CheckSeverity.Info))
            output.WriteLine(i.ToString());
        output.WriteLine($"{n} уровней за {(DateTime.UtcNow - started).TotalSeconds:0.0} с; {r.Summary}");
        Assert.Equal(0, r.Errors);
        Assert.Equal(0, r.Warnings);
        Assert.Equal(n, r.Issues.Count(i => i.Severity == CheckSeverity.Info && i.Where.StartsWith("Уровень ")));
        Assert.Contains(r.Issues, i => i.Where == "Мод" && i.Text.StartsWith("в мод войдёт файлов игры: " + n));
    }

    [SkippableFact]
    public void New_triggers_without_a_pair_and_stray_files_are_reported()
    {
        using var game = GameData.Open(RealGame.Require());
        using var t = new TempDir();
        var p = EckProject.Create(t.Sub("p"), "P", game.Install);
        var doc = new LevelDocument(StoryStart.Level, game.Read(StoryStart.Level));
        var at = Matrix4x4.CreateTranslation(StoryStart.Player + new Vector3(0, 150, 0));

        // a checkpoint: nothing to say about it
        var (name, checkpoint) = TriggerTemplates.Checkpoint();
        doc.AddTemplateInstance(TriggerTemplates.Record(name, checkpoint), TriggerTemplates.IndexKind, at, "Контрольная точка");
        p.SaveLevel(StoryStart.Level, doc.Write(), 1);
        var r = ProjectCheck.Run(game, p);
        foreach (var i in r.Ordered)
            output.WriteLine(i.ToString());
        Assert.Equal(0, r.Errors);
        Assert.Equal(0, r.Warnings);

        // an exit to exanima02 by passage 5 (exanima02 has no arrival from exanima01 by 5) and a memory on a game bit
        var exit = TriggerTemplates.Preset(TriggerKind.Exit, 3).Trigger with { A = 5 };
        doc.AddTemplateInstance(TriggerTemplates.Record(TriggerTemplates.NameFor(TriggerKind.Exit, 3)!, exit), TriggerTemplates.IndexKind, at, "Выход");
        var memory = TriggerTemplates.Preset(TriggerKind.Memory, memory: 0x4).Trigger;
        doc.AddTemplateInstance(TriggerTemplates.Record(TriggerTemplates.MemoryName(0x4), memory), TriggerTemplates.IndexKind, at, "Воспоминание");
        p.SaveLevel(StoryStart.Level, doc.Write(), 3);
        File.WriteAllBytes(Path.Combine(p.Directory, "levels", "stray.rfc"), [1, 2, 3]);
        r = ProjectCheck.Run(game, p);
        output.WriteLine("---");
        foreach (var i in r.Ordered)
            output.WriteLine(i.ToString());
        Assert.Equal(0, r.Errors);
        Assert.Contains(r.Issues, i => i.Severity == CheckSeverity.Warning && i.Text.Contains("ведёт в exanima02") && i.Text.Contains("проходом 5"));
        Assert.Contains(r.Issues, i => i.Severity == CheckSeverity.Warning && i.Text.Contains("бит 4 — это бит воспоминания самой игры"));
        Assert.Contains(r.Issues, i => i.Severity == CheckSeverity.Warning && i.Text.Contains("levels/stray.rfc"));
        Assert.Equal(3, r.Warnings);

        // a passage that has its pair (exanima02 has the arrival «Exanima01», passage 0): no warning for it
        doc.Undo();
        doc.Undo();
        var paired = TriggerTemplates.Preset(TriggerKind.Exit, 3).Trigger;
        doc.AddTemplateInstance(TriggerTemplates.Record(TriggerTemplates.NameFor(TriggerKind.Exit, 3)!, paired), TriggerTemplates.IndexKind, at, "Выход");
        p.SaveLevel(StoryStart.Level, doc.Write(), 2);
        File.Delete(Path.Combine(p.Directory, "levels", "stray.rfc"));
        r = ProjectCheck.Run(game, p);
        Assert.Equal(0, r.Warnings);

        // a script zone that calls a function the game does not have, and one with an open bracket (0.9.35)
        var zone = TriggerTemplates.Preset(TriggerKind.Script).Trigger;
        doc.AddTemplateInstance(TriggerTemplates.Record("Zone_Odd", zone with { Script = "Summon(Golem);" }), TriggerTemplates.IndexKind, at, "Зона");
        doc.AddTemplateInstance(TriggerTemplates.Record("Zone_Open", zone with { Script = "CheckpointSave(1;" }), TriggerTemplates.IndexKind, at, "Зона");
        p.SaveLevel(StoryStart.Level, doc.Write(), 4);
        r = ProjectCheck.Run(game, p);
        Assert.Contains(r.Issues, i => i.Severity == CheckSeverity.Warning && i.Text.Contains("Zone_Odd") && i.Text.Contains("«Summon»"));
        Assert.Contains(r.Issues, i => i.Severity == CheckSeverity.Error && i.Text.Contains("Zone_Open") && i.Text.Contains("не закрыта"));
        doc.Undo();
        doc.Undo();
        p.SaveLevel(StoryStart.Level, doc.Write(), 2);

        // a missing level file is an error
        File.Delete(p.LevelPath(p.FindLevel(StoryStart.Level)!));
        r = ProjectCheck.Run(game, p);
        Assert.Contains(r.Issues, i => i.Severity == CheckSeverity.Error && i.Text.Contains("файла levels/"));
    }
}
