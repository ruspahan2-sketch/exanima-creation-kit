using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Eck.Core.Assets;
using Eck.Core.Diagnostics;
using Eck.Core.Physics;
using Eck.Editor.App;
using Eck.Editor.Render;

namespace Eck.Editor.Ui;

/// <summary>
/// Physics in the level view (ТЗ §10.3): over the chosen objects — their collision spheres in the colour of the model's
/// physical material, the four particles, the centre of mass with the pull of gravity, the links (hinges, ropes,
/// slides); and the «Физика предметов» window (<see cref="PhysicsWindow"/>).
/// </summary>
public sealed partial class MainWindow
{
    private static readonly Vector4 ComMark = new(0.44f, 1f, 0.19f, 1f);
    private static readonly Vector4 ParticleMark = new(0.75f, 0.5f, 1f, 0.55f);
    private static readonly Vector4 PinMark = new(1f, 0.56f, 0.19f, 1f);
    private static readonly Vector4 AxisMark = new(0.25f, 0.88f, 0.94f, 1f);
    private static readonly Vector4 FrameMark = new(0.94f, 0.9f, 0.7f, 0.7f);

    private PhysicsWindow? _physicsWindow;
    private MenuItem? _physicsCheck;
    private readonly Dictionary<string, (PhysicsModel Model, PhysicsBody[] Bodies)?> _physicsCache = new(StringComparer.OrdinalIgnoreCase);
    private DateTime _physicsStamp;

    /// <summary>The «Вид» check that turns the physics marks on and off.</summary>
    private MenuItem PhysicsMarksCheck() =>
        _physicsCheck = Ui.Check("Физика выбранного: шары, центр масс, связи", _settings.PhysicsMarks, SetPhysicsMarks);

    public bool PhysicsMarksOn => _settings.PhysicsMarks;

    /// <summary>Body frames drawn over the chosen objects now (for checks).</summary>
    public int PhysicsFrames { get; private set; }

    /// <summary>The object's model has a physics body (for checks).</summary>
    public bool HasPhysics(RenderItem item) => PhysicsOf(item.Model) != null;

    public void SetPhysicsMarks(bool on)
    {
        _settings.PhysicsMarks = on;
        SaveSettings();
        if (_physicsCheck != null)
            _physicsCheck.IsChecked = on;
        _physicsWindow?.SetSceneToggle(on);
        DrawMarks();
        _view.Redraw();
    }

    /// <summary>Opens (or brings forward) the physics window, on the chosen object's model when it has a body; null when the game is not open.</summary>
    public PhysicsWindow? ShowPhysics(AssetPath? model = null)
    {
        if (_game is not { } game)
        {
            _status.Text = "Игра не открыта — физика читается из её моделей.";
            return null;
        }
        model ??= _selected?.Model.Path;
        if (_physicsWindow is not { IsVisible: true })
        {
            _physicsWindow = new PhysicsWindow(game, () => _project, text =>
            {
                _status.Text = text;
                _physicsCache.Clear();
                DrawMarks();
                _view.Redraw();
            }, SetPhysicsMarks, _settings.PhysicsMarks);
            if (Program.SelfTestDir != null)
            {
                _physicsWindow.WindowStartupLocation = WindowStartupLocation.Manual;
                _physicsWindow.Position = new PixelPoint(-20000, -20000);
                Ui.Quiet(_physicsWindow);
            }
            GameLook.Dress(_physicsWindow);
            _physicsWindow.Closed += (_, _) => _physicsWindow = null;
            _physicsWindow.Show(this);
        }
        else
        {
            _physicsWindow.Activate();
        }
        if (model is { } path)
            _physicsWindow.ShowModel(path);
        return _physicsWindow;
    }

    /// <summary>The physics of a model as the project changes it (cached; null — no body or not readable).</summary>
    private (PhysicsModel Model, PhysicsBody[] Bodies)? PhysicsOf(CpuModel model)
    {
        if (_game is not { } game)
            return null;
        // a change of the project's physics file empties the cache
        var stamp = _project is { } p && File.Exists(p.ScenePath(PhysicsEdits.File)) ? File.GetLastWriteTimeUtc(p.ScenePath(PhysicsEdits.File)) : DateTime.MinValue;
        if (stamp != _physicsStamp)
        {
            _physicsCache.Clear();
            _physicsStamp = stamp;
        }
        var key = $"{model.Path}|{model.ObjectSpace}";
        if (_physicsCache.TryGetValue(key, out var cached))
            return cached;
        (PhysicsModel, PhysicsBody[])? result = null;
        try
        {
            if (model.Path.Inner == null && !string.IsNullOrEmpty(model.Path.Package) && game.FindEntry(model.Path) != null)
            {
                var file = game.Read(model.Path);
                if (file.AsSpan().IndexOf(BitConverter.GetBytes(PhysicsBody.ChunkType)) >= 0)
                {
                    var edits = _project is { } project ? PhysicsEdits.Load(project).Find(model.Path) : null;
                    var (m, bodies, _) = PhysicsEdits.Apply(file, edits);
                    if (m.HasBody)
                    {
                        // the view's model space: the same matrices, read as the view built the mesh
                        var spaced = model.ObjectSpace ? m : PhysicsModel.Read(file, objectSpace: false);
                        result = (spaced, bodies);
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or Eck.Core.IO.EckFormatException or InvalidDataException or System.Text.Json.JsonException)
        {
            Log.Warn("physics", $"{model.Path}: физика не прочитана — {ex.Message}");
        }
        _physicsCache[key] = result;
        return result;
    }

    /// <summary>The physics marks of the chosen objects (added to the view's lines).</summary>
    private void DrawPhysics()
    {
        _world.OverlayLines.Clear();
        PhysicsFrames = 0;
        if (!_settings.PhysicsMarks)
            return;
        var chosen = new HashSet<object>(_group, ReferenceEqualityComparer.Instance);
        var items = _world.Items.Where(i => i.Visible && (ReferenceEquals(i, _selected) || (i.Tag != null && chosen.Contains(i.Tag)))).ToList();
        if (_selected != null)
            items.AddRange(Related(_selected).Where(i => !items.Contains(i)));
        int spheres = items.Sum(i => PhysicsOf(i.Model) is { } ph ? ph.Bodies.Sum(b => b.Spheres.Count) : 0);
        int segments = spheres > 1500 ? 6 : spheres > 400 ? 8 : 12;
        foreach (var item in items)
        {
            if (PhysicsOf(item.Model) is not { } ph)
                continue;
            int node = item.Part >= 0 && item.Part < item.Model.Parts.Count ? item.Model.Parts[item.Part].Node : -1;
            var colour = PhysicsMaterials.Of(ph.Model.MainCode).Colour;
            var ring = new Vector4(colour, 0.45f);
            for (int b = 0; b < ph.Model.Parts.Count && b < ph.Bodies.Length; b++)
            {
                var part = ph.Model.Parts[b];
                if (node >= 0 && part.NodeIndex != node)
                    continue;
                DrawBody(part, ph.Bodies[b], part.NodeToModel * item.World, ring, segments);
            }
        }
    }

    private void DrawBody(PhysicsPart part, PhysicsBody body, Matrix4x4 toWorld, Vector4 ring, int segments)
    {
        var lines = _world.OverlayLines;
        Vector3 W(Vector3 p) => Vector3.Transform(p, toWorld);
        foreach (var s in body.Spheres)
        {
            var c = W(s.Centre);
            float r = s.Radius * Scale(toWorld);
            for (int plane = 0; plane < 3; plane++)
            {
                for (int i = 0; i < segments; i++)
                {
                    float a = 2 * MathF.PI * i / segments, b = 2 * MathF.PI * (i + 1) / segments;
                    lines.Add((c + Circle(plane, a) * r, c + Circle(plane, b) * r, ring));
                }
            }
        }
        // the body's frame: the box round its spheres in the node's axes — it turns with the body (the game builds it from the spheres)
        if (body.SphereBounds is { } frame)
        {
            var corners = PhysicsCanvas.BoxCorners(frame.Min, frame.Max).Select(W).ToArray();
            foreach (var (i, j) in PhysicsCanvas.BoxEdges)
                lines.Add((corners[i], corners[j], FrameMark));
            PhysicsFrames++;
        }
        var pts = body.Particles.Select(W).ToArray();
        for (int i = 0; i < 4; i++)
        for (int j = i + 1; j < 4; j++)
            lines.Add((pts[i], pts[j], ParticleMark));
        var box = body.SphereBounds is { } sb ? (sb.Max - sb.Min).Length() * Scale(toWorld) : 30f;
        float size = Math.Clamp(box * 0.08f, 4f, 25f);
        var com = W(body.CentreOfMass);
        lines.Add((com - Vector3.UnitX * size, com + Vector3.UnitX * size, ComMark));
        lines.Add((com - Vector3.UnitY * size, com + Vector3.UnitY * size, ComMark));
        lines.Add((com - Vector3.UnitZ * size, com + Vector3.UnitZ * size, ComMark));
        // gravity: straight down from the centre of mass
        var end = com - Vector3.UnitY * size * 3;
        lines.Add((com, end, ComMark));
        lines.Add((end, end + new Vector3(size * 0.4f, size * 0.6f, 0), ComMark));
        lines.Add((end, end + new Vector3(-size * 0.4f, size * 0.6f, 0), ComMark));
        foreach (var l in body.Links)
        {
            var a = W(l.A);
            float k = size * 0.5f;
            if (l.IsPin)
            {
                lines.Add((a - Vector3.UnitX * k, a + Vector3.UnitX * k, PinMark));
                lines.Add((a - Vector3.UnitY * k, a + Vector3.UnitY * k, PinMark));
                lines.Add((a - Vector3.UnitZ * k, a + Vector3.UnitZ * k, PinMark));
            }
            else
            {
                for (int i = 0; i < 8; i++)
                {
                    float x = 2 * MathF.PI * i / 8, y = 2 * MathF.PI * (i + 1) / 8;
                    lines.Add((a + Circle(1, x) * k, a + Circle(1, y) * k, PinMark));
                }
            }
            if (l.Axis is { } axis && axis.LengthSquared() > 1e-6f)
            {
                var dir = Vector3.Normalize(Vector3.TransformNormal(axis, toWorld)) * box * 0.5f;
                lines.Add((a - dir, a + dir, AxisMark));
            }
        }
    }

    private static float Scale(Matrix4x4 m) => new Vector3(m.M11, m.M12, m.M13).Length();

    private static Vector3 Circle(int plane, float a) => plane switch
    {
        0 => new Vector3(MathF.Cos(a), MathF.Sin(a), 0),
        1 => new Vector3(MathF.Cos(a), 0, MathF.Sin(a)),
        _ => new Vector3(0, MathF.Cos(a), MathF.Sin(a)),
    };
}
