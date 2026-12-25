using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Levels;
using Eck.Core.Projects;

namespace Eck.Editor.App;

/// <summary>
/// Two editors on one project (ТЗ §13.2 «совместная работа», 0.9.41), with exanima01 saved into the run's project: the
/// editor's mark in the project folder; another computer's mark reported; another editor (the same project read on
/// its own) saving exanima01 and exanima02 — the first Ctrl+S here refused with the reason, the second goes over it,
/// the other's exanima02 stays in the project file; everything taken back (the level file as before).
/// </summary>
public sealed partial class SelfTest
{
    private async Task CollabChecks()
    {
        if (_window.Project is not { } project || _window.Document is not { } doc || _window.Game is not { } game ||
            project.FindLevel(StoryStart.Level) is not { } entry)
        {
            Check("совместная работа: проект с exanima01", false, "нет проекта, уровня или его файла в проекте");
            return;
        }
        // 1. the mark of this editor; another computer's mark is reported when the project is taken again
        var mark = ProjectLock.Read(project.Directory);
        bool marked = mark != null && ProjectLock.IsMine(mark) && string.Equals(_window.LockedProject, project.Directory, StringComparison.OrdinalIgnoreCase);
        _window.UseProject(null);
        bool released = !File.Exists(ProjectLock.PathOf(project.Directory));
        var far = new ProjectLockInfo("PC-ДРУГОЙ", 4242, "0.9.41", DateTime.UtcNow.AddMinutes(-3));
        EckJson.Save(ProjectLock.PathOf(project.Directory), far, null);
        _window.UseProject(project);
        await Frames(1);
        string warning = _window.LockWarning ?? "";
        bool takenOver = ProjectLock.Read(project.Directory) is { } now && ProjectLock.IsMine(now);
        Check("совместная работа: отметка редактора в папке проекта (editor.lock.json), уходит с проектом; " +
              "проект, открытый на другом компьютере, назван при открытии",
            marked && released && takenOver && warning.Contains("открыт и в другом редакторе: компьютер PC-ДРУГОЙ", StringComparison.Ordinal),
            $"отметка своя: {marked}; без проекта убрана: {released}; после чужой — своя: {takenOver}; «{warning}»");

        // 2. another editor saves exanima01 (the same bytes, later) and exanima02 into the project
        var levelFile = project.LevelPath(entry);
        var before = File.ReadAllBytes(levelFile);
        var two = new AssetPath("Resource.rpk", "exanima02.rfc");
        await Task.Delay(50);
        var other = EckProject.Load(project.Directory);
        other.SaveLevel(StoryStart.Level, before, 0);
        other.SaveLevel(two, game.Read(two), 0);

        // 3. an edit here; Ctrl+S refused with the reason, Ctrl+S again goes over it; the other's level stays listed
        int edits = doc.Edits;
        var light = _window.AddLight(new Vector3(StoryStart.Player.X, 0, StoryStart.Player.Z));
        await Frames(1);
        bool first = _window.SaveLevel();
        string why = _window.StatusText;
        bool firstKept = File.ReadAllBytes(levelFile).AsSpan().SequenceEqual(before);
        bool second = _window.SaveLevel();
        bool written = File.ReadAllBytes(levelFile).AsSpan().SequenceEqual(doc.Write());
        var reread = EckProject.Load(project.Directory);
        bool both = reread.FindLevel(two) != null && reread.FindLevel(StoryStart.Level) != null;

        // 4. taken back: the light undone and saved (no question: nobody else saved since), exanima02 out of the project
        _window.UndoEdit();
        bool third = _window.SaveLevel();
        bool same = File.ReadAllBytes(levelFile).AsSpan().SequenceEqual(before);
        project.RemoveLevel(two);
        bool gone = EckProject.Load(project.Directory).FindLevel(two) == null;
        Check("совместная работа: уровень, сохранённый другим редактором после открытия, — первый Ctrl+S не пишет и говорит почему, " +
              "второй пишет поверх; уровень другого (exanima02) остался в проекте; свет отменён и сохранён, exanima02 убран",
            light != null && !first && firstKept && why.Contains("изменён", StringComparison.Ordinal) && why.Contains("Ctrl+S ещё раз", StringComparison.Ordinal) &&
            second && written && both && third && same && gone && doc.Edits == edits && !doc.Dirty,
            $"свет {(light != null ? "добавлен" : "нет")}; первый Ctrl+S {first} (файл прежний {firstKept}): «{why}»; второй {second}, записан {written}; " +
            $"в проекте оба уровня: {both}; после отмены сохранён {third}, файл как был {same}; exanima02 убран {gone}");
    }
}
