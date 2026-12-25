using Avalonia.Controls;
using Avalonia.Input;
using Eck.Core.Levels;
using Eck.Editor.Ui;

namespace Eck.Editor.App;

/// <summary>
/// The user's own groups in the scene list (0.9.28, ТЗ §4.1): Ctrl+G of two things of the start room — a group at the
/// top of the list; Ctrl+G of one of them — a group inside it; folding, the filter, hiding in the view, choosing a
/// group, a copy joining its original's group; the room opened anew finds its groups in the project; Ctrl+Alt+G and
/// dissolving bring everything back.
/// </summary>
public sealed partial class SelfTest
{
    private async Task GroupChecks()
    {
        if (!_window.StartRoomOpen || _window.Document is not { } doc)
        {
            Check("свои группы в списке сцены", false, "стартовая комната не открыта");
            return;
        }
        var view = _window.View;
        static string Text(ListRow r) => r.Text;
        static bool Header(ListRow r) => Text(r) is var t && (t.StartsWith('▾') || t.StartsWith('▸'));
        var things = _window.LevelRows.Keys.OfType<LevelObject>()
            .Where(o => doc.Contains(o.Instance) && o.Model?.Contains("torch", StringComparison.OrdinalIgnoreCase) != true).Take(3).ToList();
        if (things.Count < 3)
        {
            Check("свои группы в списке сцены", false, $"в комнате вещей без факелов {things.Count}, нужно 3");
            return;
        }
        int before = _window.Groups.Count;
        int instances = doc.Instances.Count;

        // 1. Ctrl+G: a group of two things at the top of the list
        _window.SetSelection([things[0], things[1]]);
        await Frames(1);
        Press(view, PhysicalKey.G, Key.G, KeyModifiers.Control);
        await Frames(2);
        var g = _window.Groups.GroupOf(things[0].Instance);
        var rows = _window.ShownRows;
        int at0 = _window.LevelRows.TryGetValue(things[0], out var row0) ? rows.ToList().IndexOf(row0) : -1;
        int at1 = _window.LevelRows.TryGetValue(things[1], out var row1) ? rows.ToList().IndexOf(row1) : -1;
        int firstKind = rows.ToList().FindIndex(r => Header(r) && !Text(r).Contains('«'));
        string? file = _window.GroupsFile;
        bool made = g != null && _window.Groups.Count == before + 1 && g.Members.Count == 2 && rows.Count > 0 && Text(rows[0]).Contains($"«{g.Name}» (2)") &&
                    at0 is 1 or 2 && at1 is 1 or 2 && firstKind > at1 && file != null && File.Exists(file) &&
                    File.ReadAllText(file).Contains(g.Name) && doc is { Dirty: false };
        Check("Ctrl+G: группа из выбранных — наверху списка сцены, их строки под ней (не под видом), группа записана в проект, уровень не тронут", made,
            $"группа «{g?.Name}», объектов {g?.Members.Count}; первая строка «{(rows.Count > 0 ? Text(rows[0]) : "")}»; строки объектов {at0}, {at1}, " +
            $"первый вид — строка {firstKind}; файл {(file != null ? Path.GetFileName(file) : "нет")}; уровень изменён: {doc.Dirty}");
        if (g == null)
            return;

        // 2. Ctrl+G of one of them: a group inside; folding the outer hides the inner; the filter by the outer shows both
        _window.SetSelection([things[1]]);
        await Frames(1);
        Press(view, PhysicalKey.G, Key.G, KeyModifiers.Control);
        await Frames(2);
        var inner = _window.Groups.GroupOf(things[1].Instance);
        bool renamed = inner != null && _window.RenameGroup(inner, "  Самопроверка:   вложенная ");
        rows = _window.ShownRows;
        var innerHeader = rows.FirstOrDefault(r => Header(r) && Text(r).Contains("«Самопроверка: вложенная» (1)"));
        bool inset = innerHeader is { Inset: > 10 } && Text(rows[0]).Contains($"«{g.Name}» (2)");
        await WindowShot("scene_groups.png");
        _window.ToggleGroup($"«{g.Path}»");
        await Frames(1);
        bool foldedHides = !_window.ShownRows.Any(r => Text(r) == innerHeader!.Text) && _window.ShownRows.Any(r => Text(r).StartsWith($"▸ «{g.Name}»"));
        _window.ToggleGroup($"«{g.Path}»");
        var filters = (_window.SceneGroupFilter.ItemsSource as IEnumerable<string>)?.ToList() ?? [];
        _window.SceneGroupFilter.SelectedItem = $"«{g.Path}»";
        await Frames(1);
        var filtered = _window.ShownRows.Where(Header).Select(Text).ToList();
        _window.SceneGroupFilter.SelectedIndex = 0;
        await Frames(1);
        Check("вложенная группа: Ctrl+G внутри группы, переименование; свёрнутая группа прячет вложенную; фильтр по группе показывает и вложенную",
            inner != null && inner.Parent == g && renamed && inner.Name == "Самопроверка: вложенная" && inset && foldedHides &&
            filters.Contains($"«{g.Name} / Самопроверка: вложенная»") && filtered.Count == 2,
            $"вложенная «{inner?.Path}» (родитель {inner?.Parent?.Name}); отступ {innerHeader?.Inset}; свёрнута — вложенной не видно: {foldedHides}; " +
            $"фильтр → {string.Join(" | ", filtered)}");

        // 3. hidden in the view (the inner with it), the group chosen whole, shown again
        _window.SetGroupHidden(g, true);
        await Frames(1);
        bool Drawn(LevelObject o) => _window.World.Items.Where(i => ReferenceEquals(i.Tag, o)).All(i => i.Visible) &&
                                     _window.World.Items.Any(i => ReferenceEquals(i.Tag, o));
        bool hidden = !Drawn(things[0]) && !Drawn(things[1]) && Drawn(things[2]) && _window.ShownRows.Any(r => Text(r).Contains("— скрыта"));
        int chosen = _window.SelectGroup(g);
        bool all = chosen == 2 && _window.SelectedRecords.Contains(things[0].Instance) && _window.SelectedRecords.Contains(things[1].Instance);
        _window.SetGroupHidden(g, false);
        await Frames(1);
        bool back = Drawn(things[0]) && Drawn(things[1]);
        Check("«Скрыть в виде»: объекты группы (и вложенной) не рисуются; «Выбрать объекты группы» — все; «Показать» возвращает", hidden && all && back,
            $"скрыты: {hidden}; выбрано {chosen}; снова видны: {back}");

        // 4. a copy joins its original's group (Ctrl+Z takes it away); the room opened anew finds the groups in the project
        _window.SetSelection([things[0]]);
        var copy = _window.DuplicateSelected(move: false);
        bool copyIn = copy != null && _window.Groups.GroupOf(copy) == g && g.Members.Count == 2;
        _window.UndoEdit();
        await Frames(1);
        _window.RenameGroup(g, "Самопроверка: вещи");
        int index0 = doc.IndexOf(things[0].Instance), index1 = doc.IndexOf(things[1].Instance);
        // an autosave of the copy (and its undo) would be offered instead of the project's room
        _window.DropAutosave(StartRoomLevel.ProjectSource);
        _window.NewStartRoom();
        await WaitLevel(90);
        var again = _window.Document;
        var g2 = again != null && index0 >= 0 ? _window.Groups.GroupOf(again.Instances[index0]) : null;
        var inner2 = again != null && index1 >= 0 ? _window.Groups.GroupOf(again.Instances[index1]) : null;
        bool reopened = again != null && !ReferenceEquals(again, doc) && g2?.Name == "Самопроверка: вещи" && inner2?.Parent == g2 &&
                        inner2.Name == "Самопроверка: вложенная" && _window.Groups.Count == before + 2 && again.Instances.Count == instances &&
                        Text(_window.ShownRows[0]).Contains("«Самопроверка: вещи» (2)");
        Check("копия (Shift+D) попадает в группу оригинала; группы — в проекте: комната, открытая заново, находит их объекты", copyIn && reopened,
            $"копия в группе: {copyIn}; после открытия заново: «{g2?.Path}», «{inner2?.Path}», групп {_window.Groups.Count}; экземпляров {again?.Instances.Count} (было {instances})");
        if (again == null || g2 == null || inner2 == null)
            return;

        // 5. Ctrl+Alt+G takes the chosen out; dissolving brings the rest back under their kinds; nothing is removed
        var first = _window.LevelRows.Keys.OfType<LevelObject>().First(o => ReferenceEquals(o.Instance, again.Instances[index0]));
        _window.SetSelection([first]);
        await Frames(1);
        Press(view, PhysicalKey.G, Key.G, KeyModifiers.Control | KeyModifiers.Alt);
        await Frames(1);
        bool out0 = _window.Groups.GroupOf(first.Instance) == null && g2.Members.Count == 0;
        bool d1 = _window.DissolveGroup(inner2);
        bool movedUp = _window.Groups.GroupOf(again.Instances[index1]) == g2;
        bool d2 = _window.DissolveGroup(g2);
        await Frames(1);
        bool none = _window.Groups.Count == before && !_window.ShownRows.Any(r => Header(r) && Text(r).Contains('«')) &&
                    again.Instances.Count == instances && again is { Dirty: false } && File.Exists(_window.GroupsFile!);
        _window.Select(null);
        Check("Ctrl+Alt+G убирает выбранные из группы; «Распустить группу» — объекты к родителю, потом под их виды; из уровня ничего не удалено",
            out0 && d1 && movedUp && d2 && none,
            $"после Ctrl+Alt+G вне групп: {out0}; вложенная распущена — объект в «{_window.Groups.GroupOf(again.Instances[index1])?.Name ?? g2.Name}»: {movedUp}; " +
            $"групп {_window.Groups.Count}; экземпляров {again.Instances.Count}; уровень изменён: {again.Dirty}");
    }
}
