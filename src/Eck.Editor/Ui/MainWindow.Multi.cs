using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Eck.Core.Formats.Rfc;
using Eck.Core.Levels;
using Eck.Editor.Scene;
using Eck.Editor.View;

namespace Eck.Editor.Ui;

/// <summary>
/// Many objects chosen at once (0.9.6), as in Blender: Shift + click adds an object to the chosen or takes it out; a
/// frame drawn with the left button from a place with nothing to edit (the floor, a wall, the void) chooses the objects
/// whose point is inside (Shift — adds them). The last chosen is the active one. G, R, S, the gizmo (at the middle of
/// the chosen), Shift+D and Del act on all of them as one edit of the level: one Ctrl+Z undoes it.
/// </summary>
public sealed partial class MainWindow
{
    /// <summary>The chosen entries besides the active one (<see cref="SelectedEntry"/>), in the order they were chosen.</summary>
    private readonly List<object> _group = new();
    /// <summary>A change of many records is being made: the panel is shown once, after it.</summary>
    private bool _groupEdit;

    public IReadOnlyList<object> GroupEntries => _group;

    /// <summary>All the chosen entries, the active one last.</summary>
    public IReadOnlyList<object> SelectionEntries => _selectedEntry == null ? _group.ToList() : [.. _group, _selectedEntry];

    /// <summary>The records of the chosen entries that the level being edited has (the active one last).</summary>
    public IReadOnlyList<object> SelectedRecords =>
        SelectionEntries.Select(EditableRecord).OfType<object>().Distinct(ReferenceEqualityComparer.Instance).ToList()!;

    /// <summary>More than one record is chosen: the edits act on all of them.</summary>
    public bool ManySelected => _group.Count > 0 && SelectedRecords.Count > 1;

    /// <summary>What the edits and the panel call a record of the level (the self-test).</summary>
    public string NameOf(object record) => NameOfRecord(record) ?? "?";

    /// <summary>«1 объект», «3 объекта», «12 объектов».</summary>
    public static string ObjectsText(int n)
    {
        int last = n % 10, lastTwo = n % 100;
        string word = last == 1 && lastTwo != 11 ? "объект"
            : last is >= 2 and <= 4 && (lastTwo < 12 || lastTwo > 14) ? "объекта"
            : "объектов";
        return $"{n} {word}";
    }

    /// <summary>Shift + click: the entry joins the chosen (and becomes the active one) or, chosen already, leaves them.</summary>
    public void ToggleSelect(object entry)
    {
        if (EditableRecord(entry) == null)
        {
            // nothing of the level to edit in it (the character, a piece of wall): chosen alone, as by a plain click
            SelectEntry(entry, fromList: false);
            return;
        }
        var all = SelectionEntries.Where(e => EditableRecord(e) != null).ToList();
        int at = all.FindIndex(e => ReferenceEquals(e, entry));
        if (at >= 0)
            all.RemoveAt(at);
        else
            all.Add(entry);
        SetSelection(all);
    }

    /// <summary>The chosen become these entries, the last one the active one; none — nothing chosen.</summary>
    public void SetSelection(IReadOnlyList<object> entries)
    {
        var list = entries.Distinct(ReferenceEqualityComparer.Instance).OfType<object>().ToList();
        if (list.Count == 0)
        {
            Select(null);
            return;
        }
        SelectEntry(list[^1], fromList: false);
        if (list.Count == 1)
            return;
        _group.AddRange(list.Take(list.Count - 1));
        ShowGroup();
    }

    /// <summary>The chosen besides the active one lit in the view, their marks bright, the panel of many.</summary>
    private void ShowGroup()
    {
        var chosen = new HashSet<object>(_group, ReferenceEqualityComparer.Instance);
        foreach (var i in _world.Items)
        {
            if (i.Tag != null && chosen.Contains(i.Tag))
                i.Tint = i.Tint with { W = 1 };
        }
        DrawMarks();
        _view.Redraw();
        ShowGroupProperties();
    }

    /// <summary>After a change of the level: entries gone from it leave the chosen. True — many are still chosen (their panel is shown).</summary>
    private bool RefreshGroup()
    {
        if (_group.Count == 0)
            return false;
        var keep = SelectionEntries.Where(e => EditableRecord(e) != null).ToList();
        if (keep.Count == _group.Count + 1 && keep.Count > 1)
        {
            ShowGroup();
            return true;
        }
        SetSelection(keep);
        return ManySelected;
    }

    private void ShowGroupProperties()
    {
        _fields = null;
        _fieldsFor = null;
        _properties.Children.Clear();
        var records = SelectedRecords;
        _properties.Children.Add(Ui.Text($"Выбрано: {ObjectsText(records.Count)}", 15, Brushes.White, FontWeight.SemiBold));
        var names = records.Select(r => NameOfRecord(r) ?? "?").ToList();
        _properties.Children.Add(Ui.Text(string.Join(", ", names.Take(12)) + (names.Count > 12 ? $" и ещё {names.Count - 12}" : ""), 12));
        var centre = GroupPivot();
        _properties.Children.Add(Ui.Text($"Середина выбранных: x {centre.X:0}, y {centre.Y:0}, z {centre.Z:0} (см) — здесь стоят ручки", 12, Ui.Dim));
        _properties.Children.Add(Ui.Text("Правка — всех сразу", 14, Ui.Accent, FontWeight.SemiBold));
        var buttons = new WrapPanel();
        buttons.Children.Add(Ui.Button("Двигать (G)", () => StartMove(), "Все выбранные едут за мышью вместе; X / Z — по оси, Y — по высоте"));
        buttons.Children.Add(Ui.Button("Повернуть (R)", () => StartRotate(), "Все выбранные поворачиваются вокруг вертикали через их середину"));
        if (records.All(LevelDocument.CanScale))
            buttons.Children.Add(Ui.Button("Масштаб (S)", () => StartScale(), "Все выбранные больше или меньше — и расстояния между ними тоже"));
        buttons.Children.Add(Ui.Button("Удалить (Del)", DeleteSelected, "Убрать все выбранные (Ctrl + Z вернёт)"));
        buttons.Children.Add(BlenderButton(SelectedToBlender));
        buttons.Children.Add(Ui.Button("Копия (Shift+D)", () => DuplicateSelected(), "Копии всех выбранных на их местах, едут за мышью"));
        if (records.Any(CanDrop))
            buttons.Children.Add(Ui.Button("Уронить по физике", () => DropSelected(),
                "Выбранные падают по своим шарам столкновений — нижние первыми, верхние ложатся на них. Приближённый расчёт комплекта, не игры"));
        buttons.Children.Add(Ui.Button("Показать в 3D-виде  (Num .)", () => _view.FrameSelection()));
        foreach (var b in buttons.Children.OfType<Button>())
            b.Margin = new Thickness(0, 0, 6, 4);
        _properties.Children.Add(buttons);
        if (records.OfType<RfcCreature>().Where(c => !c.HasPose).ToList() is { Count: > 0 } people)
            AddTieControls(people);
        _properties.Children.Add(Ui.Text("Shift + щелчок — добавить объект к выбранным или убрать его; рамка — протянуть левой кнопкой от пола или " +
                                         "пустого места (Shift — добавить к выбранным); Esc — снять выбор. Действие над всеми — одна правка: " +
                                         "Ctrl + Z отменяет его целиком. Свойства одного объекта — щелчок по нему без Shift.", 12, Ui.Dim));
    }

    // ---------------------------------------------------------------- edits of many

    private sealed record GroupPart(object Record, float[] Saved, Matrix4x4 Start);

    /// <summary>The middle of the chosen records' points: the gizmo's place and the point a group turns and grows about.</summary>
    private Vector3 GroupPivot()
    {
        var records = SelectedRecords;
        return records.Count == 0 ? Vector3.Zero : records.Aggregate(Vector3.Zero, (a, r) => a + LevelDocument.MatrixOf(r).Translation) / records.Count;
    }

    private (List<GroupPart> Parts, Matrix4x4 Pivot) GroupNow() =>
        (SelectedRecords.Select(r => new GroupPart(r, SavedMatrix(r), LevelDocument.MatrixOf(r))).ToList(), Matrix4x4.CreateTranslation(GroupPivot()));

    /// <summary>While a tool runs: every record follows the tool's point (its move, turn or growth about the middle).</summary>
    private void PreviewGroup(List<GroupPart> parts, Matrix4x4 pivot, Matrix4x4 to)
    {
        var delta = LevelDocument.Delta(pivot, to);
        foreach (var p in parts)
            PreviewMatrix(p.Record, p.Start * delta);
    }

    private void FinishGroup(List<GroupPart> parts, Matrix4x4 pivot, Matrix4x4? to, string verb)
    {
        foreach (var p in parts)
            PutMatrix(p.Record, p.Saved);
        if (to is { } m && m != pivot && _doc is { } doc)
        {
            var delta = LevelDocument.Delta(pivot, m);
            ManyEdits(doc, $"{verb}: {ObjectsText(parts.Count)}", () =>
            {
                foreach (var p in parts.Where(p => doc.Contains(p.Record)))
                    doc.Move(p.Record, p.Start * delta);
            });
            var d = m.Translation - pivot.Translation;
            _status.Text = $"{verb}: {ObjectsText(parts.Count)}" +
                           (verb == "Передвинуть" ? $" на x {d.X:0}, y {d.Y:0}, z {d.Z:0} см"
                               : verb == "Масштаб" ? $" — {LevelDocument.ScaleOf(m) * 100:0} %"
                               : $" на {RotateTool.YawDegrees(m):0}°") +
                           ". Ctrl + Z — отменить всё вместе.";
        }
        else
        {
            foreach (var p in parts)
                ShowMatrix(p.Record);
        }
    }

    /// <summary>Edits of many records as one step of the history; the panel follows once, at the end.</summary>
    private void ManyEdits(LevelDocument doc, string text, Action body)
    {
        _groupEdit = true;
        try
        {
            doc.Batch(text, body);
        }
        finally
        {
            _groupEdit = false;
        }
        RefreshSelectionPanel();
    }

    private MoveTool CreateGroupMove(Point? from, bool drag, char axis = '\0')
    {
        var (parts, pivot) = GroupNow();
        return new MoveTool(pivot, from, m => PreviewGroup(parts, pivot, m), m => FinishGroup(parts, pivot, m, "Передвинуть"))
        {
            ConfirmOnRelease = drag,
            Step = _settings.SnapStep > 0 ? _settings.SnapStep : 10,
            ToGrid = _settings.SnapToGrid,
            Axis = axis,
            AlongLine = axis != '\0',
            Ground = GroundUnder,
        };
    }

    private RotateTool CreateGroupRotate(Point? from, bool drag)
    {
        var (parts, pivot) = GroupNow();
        return new RotateTool(pivot, from, m => PreviewGroup(parts, pivot, m), m => FinishGroup(parts, pivot, m, "Повернуть"))
        {
            ConfirmOnRelease = drag,
        };
    }

    /// <summary>A group grows about its middle: the sizes and the distances between them; null — something chosen has no size (a creature, a light).</summary>
    private ScaleTool? CreateGroupScale(Point? from, bool drag)
    {
        if (!SelectedRecords.All(LevelDocument.CanScale))
        {
            _status.Text = "Масштаб — только когда все выбранные — обстановка или объекты уровня: у существ и света его нет.";
            return null;
        }
        var (parts, pivot) = GroupNow();
        return new ScaleTool(pivot, from, m => PreviewGroup(parts, pivot, m), m => FinishGroup(parts, pivot, m, "Масштаб"))
        {
            ConfirmOnRelease = drag,
            AxisAllowed = false,
        };
    }

    private ViewTool? GroupHandleTool(GizmoHandle handle, Point at) => handle switch
    {
        GizmoHandle.MoveX => CreateGroupMove(at, drag: true, axis: 'X'),
        GizmoHandle.MoveY => CreateGroupMove(at, drag: true, axis: 'Y'),
        GizmoHandle.MoveZ => CreateGroupMove(at, drag: true, axis: 'Z'),
        GizmoHandle.MoveFree => CreateGroupMove(at, drag: true),
        GizmoHandle.TurnY => CreateGroupRotate(at, drag: true),
        GizmoHandle.Scale => CreateGroupScale(at, drag: true),
        _ => null,
    };

    private void DeleteGroup()
    {
        var records = SelectedRecords.ToList();
        var names = records.ToDictionary(r => r, r => NameOfRecord(r) ?? "?", ReferenceEqualityComparer.Instance);
        var refused = new List<string>();
        int removed = 0;
        _view.EndTool(false);
        Select(null);
        ManyEdits(_doc!, $"Удалить: {ObjectsText(records.Count)}", () =>
        {
            foreach (var r in records)
            {
                try
                {
                    _doc!.Remove(r);
                    removed++;
                }
                catch (InvalidOperationException)
                {
                    refused.Add(names[r]);
                }
            }
        });
        _status.Text = $"Удалено: {ObjectsText(removed)}." +
                       (refused.Count > 0 ? $" Не удалены (персонаж игрока или узлы, на которые ссылаются другие): {string.Join(", ", refused)}." : "") +
                       " Ctrl + Z — вернуть всё вместе.";
    }

    private object? DuplicateGroup(bool move)
    {
        var records = SelectedRecords.ToList();
        records.RemoveAll(r => r is LevelStart);
        var torches = records.Where(r => TorchRefusal(ModelOf(r)) != null).ToList();
        var copies = new List<object>();
        var pairs = new List<(object, object)>();
        _view.EndTool(false);
        var doc = _doc!;
        ManyEdits(doc, $"Копия: {ObjectsText(records.Count - torches.Count)}", () =>
        {
            foreach (var r in records.Where(r => !torches.Contains(r)))
            {
                var copy = doc.Duplicate(r, LevelDocument.MatrixOf(r));
                copies.Add(copy);
                pairs.Add((r, copy));
            }
        });
        if (copies.Count == 0)
        {
            _status.Text = TorchRefusal(StartRoom.StartTorchModel.Entry) ?? "Копировать нечего.";
            return null;
        }
        GroupCopies(pairs);
        SetSelection(copies.Select(c => EntryOfRecord(c) ?? c).ToList());
        _status.Text = $"Копии: {ObjectsText(copies.Count)} — на местах оригиналов; ведите мышью, левая кнопка — поставить." +
                       (torches.Count > 0 ? $" Факелы TorchA02 не скопированы ({torches.Count}): {TorchRefusal(StartRoom.StartTorchModel.Entry)}" : "");
        if (move && ManySelected)
            _view.StartTool(CreateGroupMove(_view.IsPointerOver ? _view.PointerAt : null, drag: false));
        else if (move && copies.Count == 1)
            _view.StartTool(CreateMove(copies[0], _view.IsPointerOver ? _view.PointerAt : null, drag: false));
        return copies[^1];
    }

    // ---------------------------------------------------------------- the frame

    private BoxSelectTool BoxTool(Point at) =>
        new(at, r => _transform.Box = r, (r, mods) =>
        {
            if (r is { } box)
                BoxSelect(box, mods.HasFlag(KeyModifiers.Shift));
        })
        {
            ConfirmOnRelease = true,
        };

    /// <summary>
    /// Chooses the objects of the level whose point is inside a frame of the view (pixels) and that are shown (hidden
    /// layers, triggers and light marks switched off are not taken); <paramref name="add"/> — to the chosen. Returns how
    /// many were inside.
    /// </summary>
    public int BoxSelect(Rect box, bool add)
    {
        if (_doc == null || _level == null)
            return 0;
        var shownTags = new HashSet<object>(_world.Items.Where(i => i.Tag != null && i.Visible && _world.LayerVisible(i.Layer)).Select(i => i.Tag!),
                                            ReferenceEqualityComparer.Instance);
        var inside = new List<object>();
        foreach (var entry in _rows.Keys)
        {
            if (EditableRecord(entry) is not { } record)
                continue;
            bool shown = entry switch
            {
                RfcNode => _showLights,
                LevelObject { Trigger: not null } => _showTriggers,
                _ => shownTags.Contains(entry),
            };
            if (shown && _view.ToScreen(LevelDocument.MatrixOf(record).Translation) is { } s && box.Contains(s))
                inside.Add(entry);
        }
        var all = add ? SelectionEntries.Where(e => EditableRecord(e) != null).ToList() : new List<object>();
        foreach (var e in inside)
        {
            if (!all.Contains(e))
                all.Add(e);
        }
        SetSelection(all);
        _status.Text = inside.Count == 0
            ? "В рамке нет объектов уровня (берётся точка объекта)." + (add ? "" : " Выбор снят.")
            : $"Рамка: {ObjectsText(inside.Count)}" + (add ? $", всего выбрано {ObjectsText(SelectedRecords.Count)}" : "") +
              ". G, R, S, Shift+D, Del — для всех сразу; Shift + щелчок — добавить или убрать один.";
        return inside.Count;
    }

    /// <summary>The box round all the chosen (Num .).</summary>
    private (Vector3 Min, Vector3 Max)? GroupBounds()
    {
        (Vector3 Min, Vector3 Max)? all = null;
        foreach (var entry in SelectionEntries)
        {
            var items = _world.Items.Where(i => ReferenceEquals(i.Tag, entry)).ToList();
            var b = items.Count > 0 ? BoxOf(items) : LevelView.BoxOf(entry);
            if (b is not { } one)
                continue;
            all = all is { } a ? (Vector3.Min(a.Min, one.Min), Vector3.Max(a.Max, one.Max)) : one;
        }
        return all;
    }
}
