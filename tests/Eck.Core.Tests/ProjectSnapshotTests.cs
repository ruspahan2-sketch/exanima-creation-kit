using System.IO.Compression;
using Eck.Core.Projects;

namespace Eck.Core.Tests;

/// <summary>Versions of a project (ТЗ §13.2): snapshots, what changed since, going back and undoing it.</summary>
public class ProjectSnapshotTests
{
    private static string Text(EckProject p, string rel) => File.ReadAllText(Path.Combine(p.Directory, rel));

    private static void Put(EckProject p, string rel, string text)
    {
        var full = Path.Combine(p.Directory, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
    }

    [Fact]
    public void A_snapshot_is_compared_and_the_project_goes_back_to_it_and_forth_again()
    {
        using var t = new TempDir();
        var p = EckProject.Create(t.Sub("proj"), "Снимки", null);
        Put(p, "levels/a.rfc", "дверь закрыта");
        Put(p, "assets/x.png", "картинка");
        Put(p, "items.json", "{}");
        var first = ProjectSnapshots.Take(p, "  до   правки дверей ");
        Assert.Equal("до правки дверей", first.Label);
        Assert.True(File.Exists(first.File));
        Assert.StartsWith(Path.Combine(p.Directory, "snapshots"), first.File);
        Assert.Equal(ProjectSnapshots.ProjectFiles(p).Count, first.Files);
        Assert.Contains(EckProject.FileName, ProjectSnapshots.ProjectFiles(p));
        Assert.DoesNotContain(ProjectSnapshots.ProjectFiles(p), f => f.StartsWith("logs/") || f.StartsWith("snapshots/"));
        Assert.Empty(ProjectSnapshots.Compare(p, first));

        // the work goes on: a change, a new file, a removed one; backups, builds and the history are not the project's version
        Put(p, "levels/a.rfc", "дверь открыта");
        Put(p, "levels/b.rfc", "новый уровень");
        File.Delete(Path.Combine(p.Directory, "assets/x.png"));
        Put(p, "builds/mod.eckmod", "мод");
        var changes = ProjectSnapshots.Compare(p, first);
        Assert.Equal(["assets/x.png — удалён после снимка", "levels/a.rfc — изменён после снимка", "levels/b.rfc — добавлен после снимка"],
            changes.Select(c => c.Text));

        // back to the snapshot: the state before is kept as a snapshot of its own
        var before = ProjectSnapshots.Restore(p, first);
        Assert.StartsWith("перед возвратом к «до правки дверей»", before.Label);
        Assert.Equal("дверь закрыта", Text(p, "levels/a.rfc"));
        Assert.Equal("картинка", Text(p, "assets/x.png"));
        Assert.False(File.Exists(Path.Combine(p.Directory, "levels/b.rfc")));
        Assert.Equal("мод", Text(p, "builds/mod.eckmod"));
        Assert.Empty(ProjectSnapshots.Compare(p, first));
        Assert.Equal("Снимки", EckProject.Load(p.Directory).Name);
        Assert.False(Directory.Exists(Path.Combine(p.Directory, "snapshots", ".restoring")));
        var history = string.Join("\n", p.History());
        Assert.Contains("Снимок проекта «до правки дверей»", history);
        Assert.Contains("Проект возвращён к снимку «до правки дверей»", history);

        // and forth again: undoing the going back
        var list = ProjectSnapshots.List(p);
        Assert.Equal(2, list.Count);
        Assert.Equal(before.Name, list[0].Name);
        Assert.Equal(before.Name, ProjectSnapshots.Find(p, "1").Name);
        Assert.Equal(first.Name, ProjectSnapshots.Find(p, Path.GetFileNameWithoutExtension(first.Name)).Name);
        ProjectSnapshots.Restore(p, ProjectSnapshots.Find(p, before.Name));
        Assert.Equal("дверь открыта", Text(p, "levels/a.rfc"));
        Assert.Equal("новый уровень", Text(p, "levels/b.rfc"));
        Assert.False(File.Exists(Path.Combine(p.Directory, "assets/x.png")));
        Assert.Equal(3, ProjectSnapshots.List(p).Count);

        ProjectSnapshots.Delete(p, first);
        Assert.Equal(2, ProjectSnapshots.List(p).Count);
        Assert.Throws<FileNotFoundException>(() => ProjectSnapshots.Find(p, first.Name));
        Assert.Equal("без подписи", ProjectSnapshots.Take(p, "   ").Label);
        Assert.Equal(ProjectSnapshots.MaxLabel, ProjectSnapshots.Take(p, new string('я', 100)).Label.Length);
    }

    [Fact]
    public void A_snapshot_that_points_outside_the_project_is_refused_before_anything_changes()
    {
        using var t = new TempDir();
        var p = EckProject.Create(t.Sub("proj"), "Чужой", null);
        Put(p, "levels/a.rfc", "своё");
        var dir = Directory.CreateDirectory(Path.Combine(p.Directory, "snapshots")).FullName;
        foreach (var (name, evil) in new[] { ("evil.zip", "../outside.txt"), ("logs.zip", "logs/history.log") })
        {
            var file = Path.Combine(dir, name);
            using (var zip = ZipFile.Open(file, ZipArchiveMode.Create))
            {
                using (var w = new StreamWriter(zip.CreateEntry(ProjectSnapshots.ManifestName).Open()))
                    w.Write("{\"label\":\"чужой\",\"takenUtc\":\"2026-12-22T00:00:00Z\",\"kitVersion\":\"0\",\"project\":\"x\",\"files\":2,\"bytes\":1}");
                using (var w = new StreamWriter(zip.CreateEntry(EckProject.FileName).Open()))
                    w.Write("{}");
                using (var w = new StreamWriter(zip.CreateEntry(evil).Open()))
                    w.Write("плохо");
            }
            var snapshot = ProjectSnapshots.Find(p, name);
            var ex = Assert.Throws<InvalidDataException>(() => ProjectSnapshots.Restore(p, snapshot));
            Assert.Contains(evil, ex.Message);
        }
        Assert.Equal("своё", Text(p, "levels/a.rfc"));
        Assert.False(File.Exists(Path.Combine(t.Path, "outside.txt")));
        // nothing was snapshotted either: the check comes first
        Assert.Equal(2, ProjectSnapshots.List(p).Count);
    }
}
