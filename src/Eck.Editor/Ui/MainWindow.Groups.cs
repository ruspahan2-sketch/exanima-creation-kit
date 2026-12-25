using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Eck.Core.Levels;
using Eck.Core.Diagnostics;
using Group = Eck.Core.Levels.SceneGroups.Group;

namespace Eck.Editor.Ui;

/// <summary>
/// The user's own groups in the scene list (ТЗ §4.1, 0.9.28), as collections in Blender: Ctrl+G makes a group of the
/// chosen objects (inside their group when they all are in one), Ctrl+Alt+G takes them out; the right button on a
/// group's title chooses its objects, hides them in the view, renames, nests and dissolves it. A grouped object is
/// listed under its group, not under its kind. The project keeps the groups per level (levels/…groups.json); the level
/// file and the game do not change.
/// </summary>
public sealed partial class MainWindow
{
    private SceneGroups _groups = new();
    private LevelDocument? _groupsDoc;
    private string? _groupsProject;

    /// <summary>The groups of the level being edited (read from the project the first time they are asked for).</summary>
    public SceneGroups Groups => GroupsNow();

    /// <summary>The project file of the open level's groups (null — no level being edited or no project yet).</summary>
    public string? GroupsFile => _doc != null && _project != null ? _project.ScenePath(SceneGroups.FileOf(_doc.Source)) : null;

    private SceneGroups GroupsNow()
    {
        if (ReferenceEquals(_doc, _groupsDoc) && _project?.Directory == _groupsProject)
            return _groups;
        _groupsDoc = _doc;
        _groupsProject = _project?.Directory;
        _groups = new SceneGroups();
        if (_doc != null && GroupsFile is { } path && File.Exists(path))
        {
            try
            {
                _groups = SceneGroups.Load(path, _doc, out int lost);
                Log.Info("groups", $"Группы уровня {_doc.Source}: {_groups.Count} (из {path})" + (lost > 0 ? $", не найдено объектов: {lost}" : ""));
                if (lost > 0)
                    Log.Warn("groups", $"{ObjectsText(lost)} из групп нет в открытой версии уровня (их удалили или правка уровня не сохранена) — " +
                                       "из групп они убраны");
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or JsonException or UnauthorizedAccessException)
            {
                Log.Warn("groups", $"Группы уровня не прочитаны ({path}): {ex.Message}");
            }
        }
        return _groups;
    }

    /// <summary>A change of the groups: made on the open level's groups, written into the project, the list and the view follow.</summary>
    private bool ChangeGroups(Func<SceneGroups, string> change)
    {
        if (_doc is not { } doc)
        {
            _status.Text = "Свои группы — у уровней, которые правятся (стартовая комната, уровни игры): откройте такой уровень.";
            return false;
        }
        string text;
        try
        {
            EnsureProject();
            text = change(GroupsNow());
        }
        catch (ArgumentException ex)
        {
            _status.Text = ex.Message;
            return false;
        }
        SaveGroups(doc);
        if (_level != null)
        {
            FillLevelList(_level);
            MarkInList(_selectedEntry);
        }
        ShowGroupVisibility();
        _status.Text = text;
        return true;
    }

    /// <summary>Writes the open level's groups into the project (when there are groups or a file of them already).</summary>
    private void SaveGroups(LevelDocument doc)
    {
        if (!ReferenceEquals(doc, _groupsDoc) || GroupsFile is not { } path || (_groups.Count == 0 && !File.Exists(path)))
            return;
        try
        {
            _groups.Save(path, doc);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn("groups", $"Группы не сохранены ({path}): {ex.Message}");
            _status.Text = "Группы не сохранены в проект: " + ex.Message;
        }
    }

    /// <summary>The objects of hidden groups are not drawn (and not picked) in the view; the others are.</summary>
    private void ShowGroupVisibility()
    {
        if (_doc == null)
            return;
        var groups = GroupsNow();
        bool any = false;
        foreach (var item in _world.Items)
        {
            if (item.Tag == null || RecordOfEntry(item.Tag) is not { } record)
                continue;
            bool show = !groups.IsHidden(record);
            any |= item.Visible != show;
            item.Visible = show;
        }
        if (any)
        {
            _world.Touch();
            DrawMarks();
            _view.Redraw();
        }
    }

    /// <summary>The models arriving after the list was made follow the hidden groups too.</summary>
    private void KeepGroupsHidden()
    {
        if (_doc != null && ReferenceEquals(_doc, _groupsDoc) && _groups.All.Any(g => g.Hidden))
            ShowGroupVisibility();
    }

    private List<object> SelectedForGroups() => SelectedRecords.Where(r => r is not LevelStart).ToList();

    /// <summary>An entry of the list whose record is in a hidden own group (its mark is not drawn, it is not picked).</summary>
    private bool HiddenByGroup(object entry) =>
        _doc != null && ReferenceEquals(_doc, _groupsDoc) && _groups.Count > 0 && RecordOfEntry(entry) is { } r && _groups.IsHidden(r);

    /// <summary>Ctrl+G: a new group of the chosen objects — inside their group when all of them are in the same one.</summary>
    public Group? GroupSelected(string? name = null)
    {
        var records = SelectedForGroups();
        if (records.Count == 0)
        {
            _status.Text = "Сначала выберите объекты уровня (щелчок, Shift + щелчок, рамка), потом Ctrl + G — новая группа из них.";
            return null;
        }
        Group? made = null;
        ChangeGroups(groups =>
        {
            var their = records.Select(groups.GroupOf).Distinct().ToList();
            var parent = their.Count == 1 ? their[0] : null;
            made = groups.Create(name, records, parent);
            return $"Новая группа «{made.Path}»: {ObjectsText(records.Count)}. Она в списке сцены наверху; правая кнопка на её " +
                   "заголовке — выбрать, скрыть, переименовать, вложить, распустить. Ctrl + Alt + G — убрать выбранные из группы.";
        });
        return made;
    }

    /// <summary>Ctrl+Alt+G: the chosen objects leave their groups (back under their kinds in the list).</summary>
    public int UngroupSelected()
    {
        var records = SelectedForGroups();
        int n = 0;
        if (_doc == null || !records.Any(r => GroupsNow().GroupOf(r) != null))
        {
            _status.Text = records.Count == 0 ? "Сначала выберите объекты, которые нужно убрать из групп." : "Выбранные объекты ни в какой группе не состоят.";
            return 0;
        }
        ChangeGroups(groups =>
        {
            n = groups.Remove(records);
            return $"Убрано из групп: {ObjectsText(n)} — они снова в списке под своими видами.";
        });
        return n;
    }

    /// <summary>The chosen objects go into this group (out of the ones they were in).</summary>
    public int AddSelectedToGroup(Group g)
    {
        var records = SelectedForGroups();
        if (records.Count == 0)
        {
            _status.Text = "Сначала выберите объекты, которые нужно положить в группу.";
            return 0;
        }
        int n = 0;
        ChangeGroups(groups =>
        {
            n = groups.Add(g, records);
            return n == 0 ? $"Выбранные уже в группе «{g.Path}»." : $"В группу «{g.Path}» добавлено: {ObjectsText(n)}.";
        });
        return n;
    }

    /// <summary>Chooses the objects of a group and of the groups inside it.</summary>
    public int SelectGroup(Group g)
    {
        if (_doc is not { } doc)
            return 0;
        var entries = GroupsNow().MembersDeep(g).Where(doc.Contains).Select(r => EntryOfRecord(r) ?? r).ToList();
        SetSelection(entries);
        _status.Text = entries.Count == 0 ? $"В группе «{g.Path}» нет объектов." : $"Выбрана группа «{g.Path}»: {ObjectsText(entries.Count)}." +
                                                                                   (g.HiddenInView ? " Она скрыта в виде." : "");
        return entries.Count;
    }

    public bool SetGroupHidden(Group g, bool hidden) => ChangeGroups(groups =>
    {
        groups.SetHidden(g, hidden);
        return hidden ? $"Группа «{g.Path}» скрыта в виде: её объекты не рисуются и не выбираются щелчком (в списке они есть). Уровень не меняется."
            : $"Группа «{g.Path}» снова видна.";
    });

    public bool RenameGroup(Group g, string name)
    {
        var was = g.Name;
        return ChangeGroups(groups =>
        {
            groups.Rename(g, name);
            return $"Группа «{was}» теперь «{g.Name}».";
        });
    }

    public bool NestGroup(Group g, Group? parent) => ChangeGroups(groups =>
    {
        groups.Nest(g, parent);
        return parent == null ? $"Группа «{g.Name}» — теперь верхняя." : $"Группа «{g.Name}» вложена в «{parent.Path}».";
    });

    public bool DissolveGroup(Group g)
    {
        var parent = g.Parent;
        return ChangeGroups(groups =>
        {
            int n = g.Members.Count;
            groups.Dissolve(g);
            return $"Группа «{g.Name}» распущена: " + (parent != null ? $"её объекты ({n}) — в группе «{parent.Path}»"
                : $"её объекты ({n}) — снова под своими видами") + ". Из уровня ничего не удалено.";
        });
    }

    /// <summary>The copies (Shift+D, Ctrl+V) join the groups of their originals.</summary>
    private void GroupCopies(IReadOnlyList<(object Original, object Copy)> pairs)
    {
        if (_doc == null || !ReferenceEquals(_doc, _groupsDoc) || !pairs.Any(p => _groups.GroupOf(p.Original) != null))
            return;
        foreach (var (original, copy) in pairs)
        {
            if (_groups.GroupOf(original) is { } g)
                _groups.Add(g, [copy]);
        }
        SaveGroups(_doc);
        if (_level != null)
        {
            FillLevelList(_level);
            MarkInList(_selectedEntry);
        }
        ShowGroupVisibility();
    }

    // ---------------------------------------------------------------- the list's menus

    /// <summary>The right button on an own group's title.</summary>
    private ContextMenu OwnGroupMenu(Group g)
    {
        var nest = new MenuItem { Header = "Вложить в группу" };
        var others = GroupsNow().All.Where(x => !GroupsNow().WithInner(g).Contains(x) && x != g.Parent).ToList();
        if (g.Parent != null)
            nest.Items.Add(Ui.Item("Наверх (не вкладывать)", () => NestGroup(g, null)));
        foreach (var other in others)
            nest.Items.Add(Ui.Item(other.Path, () => NestGroup(g, other)));
        nest.IsEnabled = nest.Items.Count > 0;
        return new ContextMenu
        {
            ItemsSource = new Control[]
            {
                Ui.Item("Выбрать объекты группы", () => SelectGroup(g)),
                Ui.Item(g.Hidden ? "Показать в виде" : "Скрыть в виде", () => SetGroupHidden(g, !g.Hidden)),
                new Separator(),
                Ui.Item("Добавить сюда выбранные", () => AddSelectedToGroup(g)),
                Ui.Item("Новая группа внутри из выбранных", () =>
                {
                    var records = SelectedForGroups();
                    if (records.Count == 0)
                    {
                        _status.Text = "Сначала выберите объекты для новой группы.";
                        return;
                    }
                    ChangeGroups(groups =>
                    {
                        var inner = groups.Create(null, records, g);
                        return $"Новая группа «{inner.Path}»: {ObjectsText(records.Count)}.";
                    });
                }),
                new Separator(),
                Ui.Item("Переименовать…", () => _ = AskGroupName(g)),
                nest,
                Ui.Item("Распустить группу", () => DissolveGroup(g)),
            },
        };
    }

    /// <summary>The right button on a kind's title: choose its objects.</summary>
    private ContextMenu KindGroupMenu(ListRow header) => new()
    {
        ItemsSource = new Control[]
        {
            Ui.Item("Выбрать объекты группы", () =>
            {
                int at = _listAll.IndexOf(header);
                var entries = _listAll.Skip(at + 1).TakeWhile(r => r.Tag is not ListGroup).Select(r => r.Tag!)
                    .Where(t => EditableRecord(t) != null).ToList();
                SetSelection(entries);
                _status.Text = entries.Count == 0 ? "В этой группе нет объектов, которые правятся." : $"Выбрано: {ObjectsText(entries.Count)}.";
            }),
            Ui.Item("Новая группа из выбранных", () => GroupSelected(), "Ctrl+G"),
        },
    };

    /// <summary>«Переименовать…»: a small window with the name.</summary>
    private async Task AskGroupName(Group g)
    {
        var box = new TextBox { Text = g.Name, MaxLength = SceneGroups.MaxName, Width = 360 };
        var w = new Window
        {
            Title = "Переименовать группу",
            Width = 420,
            SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Ui.PanelBack,
        };
        string? chosen = null;
        void Ok()
        {
            chosen = box.Text;
            w.Close();
        }
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
                Ok();
        };
        w.Content = new Border
        {
            Padding = new Thickness(16),
            Child = Ui.Column(12, Ui.Text($"Новое имя группы «{g.Path}»:", 13), box,
                Ui.Row(Ui.Button("Переименовать", Ok), Ui.Button("Отмена", () => w.Close()))),
        };
        w.Opened += (_, _) =>
        {
            box.Focus();
            box.SelectAll();
        };
        await Ui.Quiet(w).ShowDialog(this);
        if (chosen != null && chosen != g.Name)
            RenameGroup(g, chosen);
    }

    private static string OwnGroupTitle(Group g, int shown, int count, bool collapsed) =>
        $"{(collapsed ? "▸" : "▾")} «{g.Name}» ({(shown == count ? $"{count:N0}" : $"{shown:N0} из {count:N0}")})" +
        (g.Hidden ? " — скрыта" : g.HiddenInView ? " — скрыта со своей группой" : "");
}
