using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using Eck.Core.Levels;
using Eck.Editor.Render;

namespace Eck.Editor.Ui;

/// <summary>
/// The scene's list (ТЗ §4.1, §4.2): the objects by groups (a group's title folds and unfolds it), a search by name
/// and a filter by group; Ctrl+C / Ctrl+V — copy the chosen objects and put the copies where the pointer leads.
/// The user's own groups (MainWindow.Groups.cs) come first and may sit inside one another: a folded group hides the
/// groups inside it, the filter by a group shows the groups inside it too.
/// </summary>
public sealed partial class MainWindow
{
    /// <summary>
    /// A group's title row in the list: a kind of objects, or an own group (<paramref name="Own"/>) at a depth of
    /// nesting; <see cref="Id"/> is what the filter shows and what a folded group is remembered by.
    /// </summary>
    private sealed record ListGroup(string Title, int Count, int Depth = 0, Eck.Core.Levels.SceneGroups.Group? Own = null)
    {
        public string Id => Own != null ? $"«{Own.Path}»" : Title;
    }

    private const string AllGroups = "Все группы";
    private readonly TextBox _sceneSearch = new() { PlaceholderText = "Поиск по сцене: имя объекта", Margin = new Thickness(8, 0, 8, 4) };
    private readonly ComboBox _sceneGroups = new() { Margin = new Thickness(8, 0, 8, 6), HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly HashSet<string> _collapsed = new();
    private List<ListRow> _listAll = new();
    private List<ListRow> _listShown = new();
    private bool _groupsSync;

    // what Ctrl+C took: the records and the level they are in
    private List<object>? _clipboard;
    private LevelDocument? _clipboardDoc;

    public TextBox SceneSearch => _sceneSearch;
    public ComboBox SceneGroupFilter => _sceneGroups;
    /// <summary>The rows the list shows now (titles of groups included).</summary>
    public IReadOnlyList<ListRow> ShownRows => _listShown;
    public int ClipboardCount => _clipboard?.Count ?? 0;

    private Control SceneFilterBar()
    {
        ToolTip.SetTip(_sceneSearch, "Показать только объекты, в имени которых есть этот текст (большие и малые буквы не различаются)");
        ToolTip.SetTip(_sceneGroups, "Показать одну группу объектов; щелчок по заголовку группы в списке сворачивает и разворачивает её");
        _sceneSearch.TextChanged += (_, _) => ApplySceneFilter();
        _objects.ItemTemplate = new FuncDataTemplate<ListRow>((row, _) => row?.Build() ?? new Border(), supportsRecycling: false);
        // a click on a group's title folds or unfolds the group (the arrow keys only walk over it)
        _objects.Tapped += (_, e) =>
        {
            if ((e.Source as Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.Content is ListRow { Tag: ListGroup g })
                ToggleGroup(g.Id);
        };
        _sceneGroups.SelectionChanged += (_, _) =>
        {
            if (!_groupsSync)
                ApplySceneFilter();
        };
        return new StackPanel { Children = { _sceneSearch, _sceneGroups } };
    }

    /// <summary>The rows of the list anew (all of them); what is shown follows the search, the group and the folded groups.</summary>
    private void SetList(IEnumerable<ListRow> rows)
    {
        _listAll = rows.ToList();
        // the group filter offers the groups of this list (the one chosen stays if the new list has it)
        var titles = _listAll.Select(r => r.Tag).OfType<ListGroup>().Select(g => g.Id).ToList();
        var chosen = _sceneGroups.SelectedItem as string;
        _groupsSync = true;
        try
        {
            _sceneGroups.ItemsSource = titles.Prepend(AllGroups).ToList();
            _sceneGroups.SelectedItem = chosen != null && titles.Contains(chosen) ? chosen : AllGroups;
        }
        finally
        {
            _groupsSync = false;
        }
        ApplySceneFilter();
    }

    /// <summary>A group's title as it is shown now: a new row each time, so that the list draws the new words.</summary>
    private static ListRow GroupTitle(ListRow header, ListGroup g, int shown, bool collapsed) => new()
    {
        Tag = g, Inset = header.Inset, Menu = header.Menu,
        Ink = g.Own is { HiddenInView: true } ? Ui.Dim : Ui.Accent,
        Text = g.Own != null ? OwnGroupTitle(g.Own, shown, g.Count, collapsed)
            : $"{(collapsed ? "▸" : "▾")} {g.Title} ({(shown == g.Count ? $"{g.Count:N0}" : $"{shown:N0} из {g.Count:N0}")})",
    };

    /// <summary>One group's title with the rows right under it (those that match the search).</summary>
    private sealed record ListBlock(ListRow Header, ListGroup Group, List<ListRow> Members)
    {
        public int Parent { get; set; } = -1;
        public int Deep { get; set; }
    }

    /// <summary>
    /// What the list shows: rows whose text has the search, of the chosen group (and the groups inside it); a folded
    /// group shows only its title and hides the groups inside it (unless searched or chosen in the filter).
    /// </summary>
    public void ApplySceneFilter()
    {
        string query = _sceneSearch.Text?.Trim() ?? "";
        string? only = _sceneGroups.SelectedItem is string s && s != AllGroups ? s : null;
        bool Match(ListRow row) => query.Length == 0 || SearchList.Heard(row.Text).Contains(query, StringComparison.CurrentCultureIgnoreCase);
        var shown = new List<ListRow>();
        var blocks = new List<ListBlock>();
        var stack = new List<int>();
        foreach (var row in _listAll)
        {
            if (row.Tag is ListGroup g)
            {
                // the group it sits in: the nearest title before it that is less deep
                while (stack.Count > 0 && blocks[stack[^1]].Group.Depth >= g.Depth)
                    stack.RemoveAt(stack.Count - 1);
                blocks.Add(new ListBlock(row, g, new List<ListRow>()) { Parent = stack.Count > 0 ? stack[^1] : -1 });
                stack.Add(blocks.Count - 1);
                continue;
            }
            if (!Match(row))
                continue;
            if (blocks.Count == 0)
                shown.Add(row);
            else
                blocks[^1].Members.Add(row);
        }
        // the rows found in a group and in the groups inside it (inner ones come after their group)
        foreach (var b in blocks)
            b.Deep = b.Members.Count;
        for (int k = blocks.Count - 1; k >= 0; k--)
        {
            if (blocks[k].Parent >= 0)
                blocks[blocks[k].Parent].Deep += blocks[k].Deep;
        }
        IEnumerable<ListBlock> Above(ListBlock b)
        {
            for (int p = b.Parent; p >= 0; p = blocks[p].Parent)
                yield return blocks[p];
        }
        foreach (var b in blocks)
        {
            if (only != null && b.Group.Id != only && !Above(b).Any(a => a.Group.Id == only))
                continue;
            if (query.Length > 0 ? b.Deep == 0 : only == null && Above(b).Any(a => _collapsed.Contains(a.Group.Id)))
                continue;
            // a group chosen in the filter shows what is in it, folded or not: that is what it was chosen for
            bool collapsed = query.Length == 0 && only == null && _collapsed.Contains(b.Group.Id);
            shown.Add(GroupTitle(b.Header, b.Group, query.Length == 0 ? b.Group.Count : b.Deep, collapsed));
            if (!collapsed)
                shown.AddRange(b.Members);
        }
        bool sync = _listSync;
        _listSync = true;
        try
        {
            _listShown = shown;
            _objects.ItemsSource = shown;
            // the chosen object stays marked if it is shown
            var mark = _selectedEntry != null && _rows.TryGetValue(_selectedEntry, out var r) ? r
                : _selected != null ? shown.FirstOrDefault(l => l.Tag is RenderItem t && Related(_selected).Contains(t)) : null;
            _objects.SelectedItem = mark != null && shown.Contains(mark) ? mark : null;
            // a chosen group is looked at from its top
            if (only != _lastGroup && _objects.SelectedItem == null && shown.Count > 0)
                _objects.ScrollIntoView(0);
            _lastGroup = only;
        }
        finally
        {
            _listSync = sync;
        }
    }

    private string? _lastGroup;

    /// <summary>A row whose words changed (a light's strength) is drawn anew when it is on the screen.</summary>
    private void RedrawRow(ListRow row)
    {
        if (_objects.ContainerFromItem(row) is ListBoxItem c)
        {
            c.Content = null;
            c.Content = row;
        }
    }

    /// <summary>A click on a group's title folds or unfolds it (an own group is named «Путь / к группе» in quotes).</summary>
    public void ToggleGroup(string id)
    {
        if (!_collapsed.Remove(id))
            _collapsed.Add(id);
        ApplySceneFilter();
    }

    // ---------------------------------------------------------------- copy and paste

    /// <summary>Ctrl+C: remembers the chosen objects of the level; returns how many.</summary>
    public int CopySelected()
    {
        if (!CanEditSelection())
            return 0;
        _clipboard = SelectedRecords.ToList();
        _clipboardDoc = _doc;
        _status.Text = $"Скопировано: {ObjectsText(_clipboard.Count)}. Ctrl + V — вставить копию (она пойдёт за мышью, левая кнопка — поставить).";
        return _clipboard.Count;
    }

    /// <summary>Ctrl+V: copies of what Ctrl+C took, in this level, chosen and following the pointer (as Shift+D).</summary>
    public object? PasteCopied(bool move = true)
    {
        if (_clipboard == null || _clipboard.Count == 0)
        {
            _status.Text = "Сначала скопируйте объекты: выберите их и нажмите Ctrl + C.";
            return null;
        }
        if (_doc == null || !ReferenceEquals(_doc, _clipboardDoc))
        {
            _status.Text = "Скопированное — из другого уровня. Вставить можно только в тот же уровень: у каждого уровня своя база " +
                           "объектов. В этот уровень добавляйте из «Библиотеки» слева.";
            return null;
        }
        var alive = _clipboard.Where(r => _doc.Contains(r)).ToList();
        if (alive.Count == 0)
        {
            _status.Text = "Скопированных объектов в уровне уже нет (удалены). Ctrl + Z вернёт их, потом снова Ctrl + V.";
            return null;
        }
        SetSelection(alive.Select(r => EntryOfRecord(r) ?? r).ToList());
        return DuplicateSelected(move);
    }
}
