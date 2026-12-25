using Eck.Core.Assets;
using Eck.Core.Projects;

namespace Eck.Core.Tests;

/// <summary>Two editors on one project (ТЗ §13.2 «совместная работа», 0.9.41): the lock, the merged project file, the level stamp.</summary>
public class ProjectCollabTests
{
    private static readonly AssetPath One = new("Resource.rpk", "exanima01.rfc"), Two = new("Resource.rpk", "exanima02.rfc");

    [Fact]
    public void The_lock_tells_who_else_has_the_project_and_a_leftover_one_is_taken_over()
    {
        using var t = new TempDir();
        var p = EckProject.Create(t.Sub("proj"), "Вдвоём", null);
        var lockFile = ProjectLock.PathOf(p.Directory);

        // nobody before: taken, ours, gone on release
        Assert.Null(ProjectLock.Take(p.Directory));
        Assert.True(ProjectLock.Read(p.Directory) is { } mine && ProjectLock.IsMine(mine));
        Assert.Null(ProjectLock.Other(p.Directory));
        Assert.True(ProjectLock.Release(p.Directory));
        Assert.False(File.Exists(lockFile));

        // another computer: always reported, our lock written over it; our release takes ours away
        var far = new ProjectLockInfo("PC-ДРУГОЙ", 4242, "0.9.41", DateTime.UtcNow.AddMinutes(-5));
        EckJson.Save(lockFile, far, null);
        Assert.Equal(far, ProjectLock.Other(p.Directory));
        Assert.Equal(far, ProjectLock.Take(p.Directory));
        Assert.Contains("компьютер PC-ДРУГОЙ", ProjectLock.Describe(far));
        Assert.True(ProjectLock.Read(p.Directory) is { } over && ProjectLock.IsMine(over));

        // this computer, another process: reported while it runs, a leftover of a crash is not
        var near = new ProjectLockInfo(Environment.MachineName, Environment.ProcessId + 1, "0.9.40", DateTime.UtcNow);
        EckJson.Save(lockFile, near, null);
        Assert.Equal(near, ProjectLock.Other(p.Directory, _ => true));
        Assert.Null(ProjectLock.Take(p.Directory, _ => false));
        Assert.True(ProjectLock.Read(p.Directory) is { } taken && ProjectLock.IsMine(taken));

        // another editor's lock is not ours to remove
        EckJson.Save(lockFile, far, null);
        Assert.False(ProjectLock.Release(p.Directory));
        Assert.True(File.Exists(lockFile));

        // the lock is no part of the project's archive or snapshots; a new project tells git what to leave out
        Assert.DoesNotContain(ProjectLock.FileName, ProjectSnapshots.ProjectFiles(p));
        Assert.Contains(ProjectLock.FileName, EckProject.NotArchived);
        var ignore = File.ReadAllText(Path.Combine(p.Directory, ".gitignore"));
        Assert.Contains("backups/", ignore);
        Assert.Contains(ProjectLock.FileName, ignore);
    }

    [Fact]
    public void Two_editors_saving_one_project_keep_each_other_s_levels()
    {
        using var t = new TempDir();
        var a = EckProject.Create(t.Sub("proj"), "Вдвоём", null);
        var b = EckProject.Load(a.Directory);

        // A saves exanima01, B (which read the project before) saves exanima02: both stay listed
        a.SaveLevel(One, [1, 2, 3], 3);
        b.SaveLevel(Two, [4, 5], 2);
        var fresh = EckProject.Load(a.Directory);
        Assert.NotNull(fresh.FindLevel(One));
        Assert.NotNull(fresh.FindLevel(Two));
        // and A sees B's level without being opened again
        Assert.NotNull(a.FindLevel(Two));

        // B removes A's level: it stays removed although A's memory still lists it
        Assert.True(b.RemoveLevel(One));
        a.Save();
        Assert.DoesNotContain(EckProject.Load(a.Directory).Levels, l => l.Source == One.ToString());
        Assert.DoesNotContain(a.Levels, l => l.Source == One.ToString());
        Assert.NotNull(a.FindLevel(Two));

        // the level's stamp: A opened exanima02, B saved it again — A sees the change
        var opened = a.LevelStamp(Two);
        Assert.NotNull(opened);
        Thread.Sleep(20);
        b.SaveLevel(Two, [4, 5, 6], 1);
        var now = a.LevelStamp(Two);
        Assert.NotNull(now);
        Assert.NotEqual(opened, now);
        Assert.Equal(3, now!.Length);
        // a level the project did not have when opened has no stamp
        Assert.Null(a.LevelStamp(new AssetPath("Resource.rpk", "exanima03.rfc")));
    }
}
