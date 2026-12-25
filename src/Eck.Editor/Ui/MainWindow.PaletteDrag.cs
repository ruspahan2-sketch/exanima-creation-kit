using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;
using Eck.Core.Diagnostics;
using Eck.Core.Levels;
using Eck.Editor.Render;
using Eck.Editor.Scene;

namespace Eck.Editor.Ui;

/// <summary>
/// Dragging a tile of the library into the 3D view (0.9.50): the thing itself goes under the pointer over the scene's
/// surfaces, a ring on the floor under it, and stays where the button is let go. Esc, or letting go outside the scene, puts
/// nothing. The level is not touched until then: one drop is one edit.
/// </summary>
public sealed partial class MainWindow
{
    private const string GhostLayer = "ghost";
    /// <summary>How far before a wall something without a place on it goes to the floor (cm).</summary>
    private const float BeforeWall = 45;

    private sealed class Drag
    {
        public required PaletteTile Tile;
        /// <summary>The picture that follows the pointer outside the scene.</summary>
        public required Border Card;
        public StageScene? Scene;
        public List<RenderItem> Ghost = [];
        /// <summary>Where the ghost's parts stand in the thing's own space.</summary>
        public List<Matrix4x4> Stand = [];
        public Matrix4x4 Turn = Matrix4x4.Identity;
        public Vector3? At;
        /// <summary>The pointer is on a wall: which way it looks.</summary>
        public Vector3? Wall;
        public bool Asked;
    }

    private Drag? _drag;

    /// <summary>What is being dragged from the library now (null — nothing).</summary>
    public PaletteTile? DraggedTile => _drag?.Tile;
    /// <summary>Where it would land (null — the pointer is not over the scene).</summary>
    public Vector3? DragPoint => _drag?.At;
    /// <summary>The ghost's parts in the view.</summary>
    public int DragGhosts => _drag?.Ghost.Count(g => g.Visible) ?? 0;

    private void DragTile(PaletteTile tile, PointerEventArgs e)
    {
        if (_drag == null)
        {
            var picture = new Image { Width = 64, Height = 64, Stretch = Stretch.Uniform };
            tile.Picture?.Invoke(b => picture.Source = b);
            var card = new Border
            {
                Background = Ui.Overlay, BorderBrush = Ui.Chosen, BorderThickness = new Thickness(1), Padding = new Thickness(4), IsHitTestVisible = false,
                Child = Ui.Column(2, picture, Ui.Text(tile.Title, 11)), MaxWidth = 120,
            };
            OverlayLayer.GetOverlayLayer(this)?.Children.Add(card);
            _drag = new Drag { Tile = tile, Card = card };
        }
        var at = e.GetPosition(this);
        Canvas.SetLeft(_drag.Card, at.X + 14);
        Canvas.SetTop(_drag.Card, at.Y + 14);
        MoveDrag(OverView(e) ? e.GetPosition(_view) : null);
    }

    /// <summary>The pointer is over the scene itself, not over a window that floats above it.</summary>
    private bool OverView(PointerEventArgs e) =>
        new Rect(_view.Bounds.Size).Contains(e.GetPosition(_view)) &&
        !_gameWindows.Values.Any(w => w.IsVisible && new Rect(w.Bounds.Size).Contains(e.GetPosition(w)));

    /// <summary>The dragged thing under a point of the view (null — the pointer left the scene): it stands on what is under the pointer.</summary>
    private void MoveDrag(Point? p)
    {
        if (_drag is not { } d)
            return;
        if (p is not { } point || _doc == null)
        {
            d.At = null;
            d.Card.IsVisible = true;
            foreach (var g in d.Ghost)
                g.Visible = false;
            DrawDragMark(null, 0);
            if (p != null && _doc == null)
                _status.Text = NotEditableText(null);
            return;
        }
        if (!d.Asked && d.Tile.Scene is { } make)
        {
            d.Asked = true;
            LoadGhost(d, make);
        }
        (d.At, d.Wall) = SurfaceAt(point);
        PlaceGhost(d);
        _status.Text = $"«{d.Tile.Title}»: отпустите кнопку — встанет здесь. Esc — не ставить.";
    }

    private async void LoadGhost(Drag d, Func<ModelLibrary, Task<StageScene?>> make)
    {
        StageScene? scene = null;
        try
        {
            scene = await make(_library);
        }
        catch (Exception ex)
        {
            Log.Warn("palette", $"{d.Tile.Key}: {ex.Message}");
        }
        if (scene == null || !ReferenceEquals(_drag, d))
            return;
        d.Scene = scene;
        d.Turn = d.Tile.Turn?.Invoke(scene) ?? Matrix4x4.Identity;
        d.Ghost = scene.Copy(Matrix4x4.Identity, GhostLayer);
        d.Stand = d.Ghost.Select(g => g.World).ToList();
        foreach (var g in d.Ghost)
            g.Visible = false;
        _world.Items.AddRange(d.Ghost);
        PlaceGhost(d);
    }

    private void PlaceGhost(Drag d)
    {
        if (d.At is not { } at)
            return;
        float radius = 40;
        if (d.Scene is { } s)
        {
            // as it will be put: a thing — its lowest point on the surface, a creature — its feet
            bool body = d.Tile.Key == "start" || d.Tile.Key.StartsWith("race", StringComparison.Ordinal) || d.Tile.Key.StartsWith("creature", StringComparison.Ordinal);
            var floor = d.Wall is { } w && d.Tile.OnWall == null ? FloorBy(at, w, BeforeWall) : at;
            var m = d.Tile.Snap?.Invoke(floor) ?? (d.Wall is { } wall && d.Tile.OnWall != null ? ByWall(s.Min, s.Max, at, wall)
                : body ? d.Turn * Matrix4x4.CreateTranslation(floor) : Resting(s.Min, s.Max, d.Turn, floor));
            at = m.Translation with { Y = floor.Y };
            for (int i = 0; i < d.Ghost.Count; i++)
            {
                d.Ghost[i].World = d.Stand[i] * m;
                d.Ghost[i].Visible = true;
            }
            radius = Math.Clamp(MathF.Max(s.Size.X, s.Size.Z) * 0.6f, 20, 200);
        }
        // over the scene the thing itself is seen, not its card
        d.Card.IsVisible = d.Ghost.Count == 0;
        DrawDragMark(at, radius);
    }

    /// <summary>A ring on the floor under the dragged thing.</summary>
    private void DrawDragMark(Vector3? at, float radius)
    {
        _world.ToolLines.Clear();
        if (at is { } c)
        {
            var colour = new Vector4(1f, 0.72f, 0.36f, 1f);
            const int n = 28;
            Vector3 P(int i) => c + new Vector3(MathF.Cos(i * MathF.Tau / n), 0, MathF.Sin(i * MathF.Tau / n)) * radius + new Vector3(0, 1.5f, 0);
            for (int i = 0; i < n; i++)
                _world.ToolLines.Add((P(i), P(i + 1), colour));
        }
        _view.Redraw();
    }

    /// <summary>
    /// What is under a point of the view: a surface of the scene, else the floor of the level. On a wall — also which way it looks:
    /// the walls of the grid as they are without their stones (<see cref="WallMount.OnGrid"/>), anything else as its face lies.
    /// </summary>
    private (Vector3? At, Vector3? Wall) SurfaceAt(Point p)
    {
        var (o, dir) = _view.RayAt(p);
        if (_world.PickTriangle(o, dir, Solid) is { } hit)
        {
            var t = hit.Item.Model.Triangles;
            int k = hit.Triangle * 3;
            var face = Vector3.TransformNormal(Vector3.Cross(t[k + 1] - t[k], t[k + 2] - t[k]), hit.Item.World);
            face = face.LengthSquared() > 1e-9f ? Vector3.Normalize(face) : Vector3.UnitY;
            if (Vector3.Dot(face, dir) > 0)
                face = -face;
            if (hit.Item.Layer == "walls" && _doc?.Grid is { } grid && MathF.Abs(face.Y) < 0.8f && hit.Point.Y > 12 && WallMount.OnGrid(grid, hit.Point, face) is var (at, wall))
                return (at, wall);
            // a pillar, a wall of the project's own shapes, the side of a cupboard: upright
            if (MathF.Abs(face.Y) < 0.25f && hit.Point.Y > 12)
                return (hit.Point, Vector3.Normalize(face with { Y = 0 }));
            return (hit.Point, null);
        }
        return (_view.PlaneAt(p, new Vector3(0, _characterPoint?.Feet.Y ?? 0, 0), Vector3.UnitY) is { } floor && Vector3.Distance(floor, o) < 20000 ? floor : null, null);
    }

    private void DropTile(PaletteTile tile, PointerEventArgs e)
    {
        var (at, wall) = (_drag?.At, _drag?.Wall);
        EndDrag();
        if (at is { } point)
            PutTile(tile, point, wall);
        else
            _status.Text = $"«{tile.Title}» не поставлен: отпустите кнопку над сценой.";
    }

    /// <summary>The drag is over: the ghost, its ring and the card go.</summary>
    private void EndDrag()
    {
        if (_drag is not { } d)
            return;
        _drag = null;
        (d.Card.Parent as Panel)?.Children.Remove(d.Card);
        foreach (var g in d.Ghost)
            _world.Items.Remove(g);
        DrawDragMark(null, 0);
    }

    /// <summary>Drags a tile over a point of the view and, with <paramref name="drop"/>, lets it go there (the self-test).</summary>
    public async Task<string?> DragTo(PaletteTile tile, Point p, bool drop = true)
    {
        _drag = new Drag { Tile = tile, Card = new Border() };
        MoveDrag(p);
        for (int i = 0; i < 500 && _drag is { Asked: true, Ghost.Count: 0 }; i++)
            await Task.Delay(20);
        MoveDrag(p);
        if (!drop)
            return null;
        var (at, wall) = (_drag?.At, _drag?.Wall);
        EndDrag();
        return at is { } point ? PutTile(tile, point, wall) : "мимо сцены";
    }

    /// <summary>Ends a drag of <see cref="DragTo"/> without putting anything.</summary>
    public void DropNothing() => EndDrag();
}
