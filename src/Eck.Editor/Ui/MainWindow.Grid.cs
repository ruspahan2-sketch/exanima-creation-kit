using System.Numerics;
using Avalonia.Controls;
using Eck.Core.Levels;

namespace Eck.Editor.Ui;

/// <summary>
/// The grid and the snap (ТЗ §5.4): Ctrl while moving goes in steps of the chosen size (1…100 cm) — from where the
/// object was, or onto the grid's nodes; «Вид → Сетка на полу» draws the grid round the chosen object.
/// </summary>
public sealed partial class MainWindow
{
    public static readonly float[] SnapSteps = [1, 5, 10, 25, 50, 100];
    private readonly List<MenuItem> _snapItems = new();
    private MenuItem? _snapGridItem, _gridItem;

    /// <summary>«Правка → Шаг с Ctrl»: the step, and «к узлам сетки».</summary>
    private MenuItem SnapMenu()
    {
        var menu = Ui.Menu("Шаг с Ctrl");
        foreach (var step in SnapSteps)
        {
            var item = new MenuItem { Header = $"{step:0} см", ToggleType = MenuItemToggleType.Radio, IsChecked = Math.Abs(_settings.SnapStep - step) < 0.01f };
            item.Click += (_, _) => SetSnap(step, null);
            _snapItems.Add(item);
            menu.Items.Add(item);
        }
        menu.Items.Add(new Separator());
        _snapGridItem = Ui.Check("К узлам сетки (иначе — шагами от прежнего места)", _settings.SnapToGrid, v => SetSnap(null, v));
        menu.Items.Add(_snapGridItem);
        return menu;
    }

    /// <summary>Sets the snap step (cm) and/or the grid snap; the menu, the settings and the grid follow.</summary>
    public void SetSnap(float? step, bool? toGrid)
    {
        if (step is { } s)
            _settings.SnapStep = Math.Clamp(s, 1, 100);
        if (toGrid is { } g)
            _settings.SnapToGrid = g;
        for (int k = 0; k < _snapItems.Count; k++)
            _snapItems[k].IsChecked = Math.Abs(_settings.SnapStep - SnapSteps[k]) < 0.01f;
        if (_snapGridItem != null)
            _snapGridItem.IsChecked = _settings.SnapToGrid;
        SaveSettings();
        _status.Text = $"Ctrl при движении — {(_settings.SnapToGrid ? "к узлам сетки" : "шагами")} по {_settings.SnapStep:0} см.";
        DrawMarks();
        _view.Redraw();
    }

    private MenuItem GridMenuItem() =>
        _gridItem = Ui.Check("Сетка на полу", _settings.ShowGrid, v => SetGrid(v));

    public void SetGrid(bool on)
    {
        _settings.ShowGrid = on;
        if (_gridItem != null)
            _gridItem.IsChecked = on;
        SaveSettings();
        DrawMarks();
        _view.Redraw();
    }

    /// <summary>The grid's cell (cm): the snap step when Ctrl snaps to the grid (at least 10 cm), else 1 m.</summary>
    public float GridCell => _settings.SnapToGrid ? Math.Max(_settings.SnapStep, 10) : 100;

    /// <summary>The lines of the grid drawn now (the self-test).</summary>
    public int GridLines { get; private set; }

    /// <summary>The grid on the floor round the chosen object (else the character's point, else the scene's origin).</summary>
    private void DrawGrid()
    {
        GridLines = 0;
        if (!_settings.ShowGrid)
            return;
        var centre = SelectedRecord is { } r ? LevelDocument.MatrixOf(r).Translation
            : _selected != null ? _selected.World.Translation
            : _characterPoint?.Feet ?? Vector3.Zero;
        float cell = GridCell;
        int n = cell >= 100 ? 20 : cell >= 25 ? 40 : 50;
        int major = cell >= 100 ? 5 : 10;
        float cx = MathF.Round(centre.X / cell) * cell, cz = MathF.Round(centre.Z / cell) * cell, y = centre.Y + 1;
        var minor = new Vector4(0.55f, 0.66f, 0.78f, 0.28f);
        var bright = new Vector4(0.62f, 0.78f, 0.95f, 0.55f);
        for (int k = -n; k <= n; k++)
        {
            // a line is bright on the grid's big steps, counted from the origin (they stay put when the centre moves)
            long ix = (long)MathF.Round(cx / cell) + k, iz = (long)MathF.Round(cz / cell) + k;
            float x = cx + k * cell, z = cz + k * cell;
            _world.Lines.Add((new Vector3(x, y, cz - n * cell), new Vector3(x, y, cz + n * cell), ix % major == 0 ? bright : minor));
            _world.Lines.Add((new Vector3(cx - n * cell, y, z), new Vector3(cx + n * cell, y, z), iz % major == 0 ? bright : minor));
            GridLines += 2;
        }
    }
}
