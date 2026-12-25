using Eck.Core.Projects;

namespace Eck.Core.Tests;

/// <summary>The interface a project remembers (0.9.58).</summary>
public class WorkspaceTests
{
    [Fact]
    public void A_project_remembers_its_interface_and_writes_only_changes()
    {
        using var t = new TempDir();
        var p = EckProject.Create(t.Sub("p"), "P", null);
        Assert.Null(Workspace.Load(p));
        var w = new Workspace { Level = "Resource.rpk/arena1.rfc", Closed = ["log"], Folded = ["Обстановка"] };
        w.Panels["left"] = 412;
        w.Ticks["grid"] = true;
        w.Chosen["library"] = "Существа";
        w.Views["Resource.rpk/arena1.rfc"] = new WorkspaceView { Free = true, Eye = [1, 2, 3.5f], Yaw = 0.25f, Zoom = 1300 };
        Assert.True(w.Save(p));
        Assert.False(w.Save(p));
        var r = Workspace.Load(p)!;
        Assert.Equal((412d, true, "Существа", "log", "Обстановка", w.Level), (r.Panels["left"], r.Ticks["grid"], r.Chosen["library"], r.Closed.Single(), r.Folded.Single(), r.Level));
        Assert.Equal([1, 2, 3.5f], r.Views[w.Level].Eye);
        r.Ticks["grid"] = false;
        Assert.True(r.Save(p));
        // the project itself is as it was: its file says nothing of the interface
        Assert.DoesNotContain("workspace", File.ReadAllText(Path.Combine(p.Directory, EckProject.FileName)));
    }

    [Fact]
    public void A_broken_file_changes_nothing()
    {
        using var t = new TempDir();
        var p = EckProject.Create(t.Sub("p"), "P", null);
        File.WriteAllText(Workspace.PathOf(p), "{ \"panels\": [");
        Assert.Null(Workspace.Load(p));
        File.WriteAllText(Workspace.PathOf(p), "{ \"level\": \"x\", \"новое\": 5 }");
        Assert.Equal("x", Workspace.Load(p)!.Level);
    }
}
