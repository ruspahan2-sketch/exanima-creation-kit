using Eck.Core.Levels;
using Eck.Core.Projects;
using Eck.Editor.Ui;

namespace Eck.Editor.App;

/// <summary>
/// «Проект → Версии проекта (снимки)…» (0.9.27, ТЗ §13.2): a snapshot of the start room as saved; a copy of a thing is
/// saved after it — «Что изменилось» names the level's file; back to the snapshot: the room opens again without the
/// copy, the state before is a snapshot of its own; back to that one: the copy is there again; and back to the first.
/// </summary>
public sealed partial class SelfTest
{
    private async Task SnapshotChecks()
    {
        if (!_window.StartRoomOpen || _window.Document == null || _window.Project == null)
        {
            Check("версии проекта", false, "стартовая комната или проект не открыты");
            return;
        }
        var view = _window.View;
        var w = _window.ShowSnapshots();
        try
        {
            await Frames(2);
            int before = w.Snapshots.Count;
            w.Label.Text = "самопроверка: до копии";
            var first = w.Take();
            bool took = first != null && w.Snapshots.Count == before + 1 && w.Selected?.Name == first.Name &&
                        w.State.Text?.StartsWith("Снимок сделан") == true && _window.Document is { Dirty: false } && OffScreen.IsOff(w);
            Check("«Проект → Версии проекта»: снимок сохранённого проекта с подписью — в списке, выбран", took,
                $"«{w.State.Text}»; снимков {before} → {w.Snapshots.Count}; окно вне экранов: {OffScreen.IsOff(w)}");
            if (first == null)
                return;
            int count0 = _window.Document!.Instances.Count;

            // a copy of a thing of the room, saved into the project
            var thing = _window.World.Items.FirstOrDefault(i => i.Tag is LevelObject o && o.Model?.Contains("torch", StringComparison.OrdinalIgnoreCase) != true);
            _window.Select(thing);
            _window.DuplicateSelected(move: false);
            bool saved = _window.SaveLevel();
            int count1 = _window.Document!.Instances.Count;
            w.Refresh();
            w.Select(first);
            var changes = w.Compare();
            bool named = changes.Any(c => c.Path.StartsWith("levels/", StringComparison.Ordinal)) &&
                         (w.ChangesText.Contains("изменён после снимка") || w.ChangesText.Contains("добавлен после снимка"));
            await Frames(2);
            PlainShot(w, "snapshots.png");
            Check("правка после снимка: «Что изменилось» называет файл уровня", named && saved && count1 == count0 + 1,
                $"объектов {count0} → {count1}, сохранено: {saved}; {string.Join("; ", changes.Select(c => c.Text))}");

            // back to the snapshot: the room opens again as it was
            async Task<bool> Back(ProjectSnapshot to)
            {
                w.Select(to);
                w.Restore();
                return await Until(() =>
                {
                    view.Redraw();
                    return _window.LevelLoaded && _window.StartRoomOpen && _window.Document != null && view.Renderer is { PendingUploads: 0 } &&
                           w.State.Text?.StartsWith("Проект возвращён") == true;
                }, 60);
            }
            bool back = await Back(first);
            await Frames(2);
            var undo = w.Snapshots.FirstOrDefault(s => s.Label.StartsWith("перед возвратом к «самопроверка: до копии»", StringComparison.Ordinal));
            bool restored = back && _window.Document!.Instances.Count == count0 && undo != null && w.Snapshots.Count == before + 2 &&
                            ProjectSnapshotsCompareEmpty(first);
            Check("вернуть проект к снимку: комната снова без копии, прежнее состояние — снимком «перед возвратом…»", restored,
                $"возвращено: {back}; объектов {_window.Document?.Instances.Count} (было {count0}); снимков {w.Snapshots.Count}; «{w.State.Text}»");
            await WindowShot("window_snapshots.png");

            // undone: back to the state before — the copy is there again; then to the first once more
            bool again = undo != null && await Back(undo);
            await Frames(2);
            int count2 = _window.Document?.Instances.Count ?? -1;
            bool final = await Back(first);
            await Frames(2);
            Check("возврат отменяется так же: снова копия; затем — снова как в первом снимке", again && count2 == count0 + 1 && final &&
                                                                                               _window.Document!.Instances.Count == count0,
                $"после отмены объектов {count2} (ждём {count0 + 1}); в конце {_window.Document?.Instances.Count} (ждём {count0}); снимков {w.Snapshots.Count}");
        }
        finally
        {
            w.Close();
            _window.Select(null);
        }
    }

    private bool ProjectSnapshotsCompareEmpty(ProjectSnapshot s) =>
        _window.Project is { } p && ProjectSnapshots.Compare(p, s).Count == 0;
}
