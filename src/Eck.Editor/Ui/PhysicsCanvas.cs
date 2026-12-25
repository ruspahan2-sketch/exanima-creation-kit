using System.Globalization;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Eck.Core.Models;
using Eck.Core.Physics;

namespace Eck.Editor.Ui;

/// <summary>
/// A model's physics in two flat views (front: X across, Y up; side: Z across, Y up), in model coordinates: the mesh's
/// edges in the colour of their physical material, the collision spheres, the four particles of each body with their
/// shares of the mass, the centre of mass with the pull of gravity, and the links (pins, ropes, slides). A click
/// chooses the body under the pointer.
/// </summary>
public sealed class PhysicsCanvas : Control
{
    public const double LegendHeight = 92;
    private const int MaxTriangles = 9000;

    private static readonly IBrush Back = new SolidColorBrush(Color.FromRgb(0x14, 0x14, 0x16));
    private static readonly IBrush PanelBack = new SolidColorBrush(Color.FromRgb(0x1A, 0x1B, 0x1F));
    private static readonly Color ComColour = Color.FromRgb(0x70, 0xFF, 0x30);
    private static readonly Color ParticleColour = Color.FromRgb(0xC0, 0x80, 0xFF);
    private static readonly Color PinColour = Color.FromRgb(0xFF, 0x90, 0x30);
    private static readonly Color AxisColour = Color.FromRgb(0x40, 0xE0, 0xF0);
    private static readonly Color BoundsColour = Color.FromRgb(0xF0, 0xE6, 0xB4);

    private PhysicsModel? _model;
    private PhysicsBody[] _bodies = [];
    private ModelData? _mesh;
    private Func<string, string>? _codeOfMaterial;
    private string _mainCode = "";
    private int _selected = -1;
    private (Rect Area, Func<Vector3, Point> Map, int AxisX)[] _panels = [];

    public PhysicsCanvas()
    {
        ClipToBounds = true;
        Focusable = true;
    }

    /// <summary>The chosen body (index into the model's parts); −1 — none.</summary>
    public int SelectedBody
    {
        get => _selected;
        set
        {
            _selected = value;
            InvalidateVisual();
        }
    }

    public event Action<int>? BodyPicked;

    /// <summary>The chosen link of the chosen body: a rope's zone is drawn for it.</summary>
    public int SelectedLink
    {
        get => _selectedLink;
        set
        {
            _selectedLink = value;
            InvalidateVisual();
        }
    }

    private int _selectedLink;

    /// <summary>Rope zones drawn (the sphere a rope's body point stays in, both views).</summary>
    public int DrawnRopeZones { get; private set; }

    /// <summary>Shows a model: its physics (bodies as changed), its mesh, and how to tell a surface material's physical code.</summary>
    public void Show(PhysicsModel? model, PhysicsBody[] bodies, ModelData? mesh, Func<string, string>? codeOfMaterial, string? mainCode = null)
    {
        _mainCode = mainCode ?? model?.MainCode ?? "";
        _model = model;
        _bodies = bodies;
        _mesh = mesh;
        _codeOfMaterial = codeOfMaterial;
        if (_selected >= bodies.Length)
            _selected = bodies.Length > 0 ? 0 : -1;
        InvalidateVisual();
    }

    /// <summary>What the views hold now (for checks): spheres drawn, triangles drawn, panels.</summary>
    public int DrawnSpheres { get; private set; }
    public int DrawnTriangles { get; private set; }
    /// <summary>Body frames drawn (the box round a body's spheres, in both views).</summary>
    public int DrawnFrames { get; private set; }
    public int Panels => _panels.Length;

    /// <summary>Where a point of model space is on the canvas, in the first panel (front view); null — nothing shown.</summary>
    public Point? FrontPoint(Vector3 model) => _panels.Length > 0 ? _panels[0].Map(model) : null;

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (_model == null || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;
        var p = e.GetPosition(this);
        int best = -1;
        double bestD = double.MaxValue;
        foreach (var (area, map, _) in _panels)
        {
            if (!area.Contains(p))
                continue;
            for (int b = 0; b < _model.Parts.Count && b < _bodies.Length; b++)
            {
                var part = _model.Parts[b];
                foreach (var s in _bodies[b].Spheres)
                {
                    var c = map(part.ToModel(s.Centre));
                    double d = Math.Sqrt((c.X - p.X) * (c.X - p.X) + (c.Y - p.Y) * (c.Y - p.Y));
                    if (d < bestD)
                    {
                        bestD = d;
                        best = b;
                    }
                }
            }
        }
        if (best >= 0 && bestD < 40)
        {
            _selected = best;
            InvalidateVisual();
            BodyPicked?.Invoke(best);
            e.Handled = true;
        }
    }

    public override void Render(DrawingContext context)
    {
        var size = Bounds.Size;
        context.FillRectangle(Back, new Rect(size));
        _panels = [];
        DrawnSpheres = DrawnTriangles = DrawnFrames = DrawnRopeZones = 0;
        if (_model == null)
        {
            Caption(context, "Выберите модель в списке слева", new Point(20, 20), Colors.Gray, 14);
            return;
        }
        // the extent of everything shown, in model space
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        void Grow(Vector3 v, float r = 0)
        {
            min = Vector3.Min(min, v - new Vector3(r));
            max = Vector3.Max(max, v + new Vector3(r));
        }
        if (_mesh is { IsEmpty: false })
        {
            Grow(_mesh.BoundsMin);
            Grow(_mesh.BoundsMax);
        }
        for (int b = 0; b < _model.Parts.Count && b < _bodies.Length; b++)
        {
            var part = _model.Parts[b];
            foreach (var s in _bodies[b].Spheres)
                Grow(part.ToModel(s.Centre), s.Radius);
            // the particles may stand far outside the model (the arena door's span 5 m): the view fits the model, they may fall outside it
            Grow(part.ToModel(_bodies[b].CentreOfMass));
            // ropes: their support points too (the cross must be seen; the zone circle may still go past the edge)
            foreach (var l in _bodies[b].Links)
                if (l.IsRope)
                    Grow(part.Support(l.B));
        }
        if (min.X > max.X)
            return;
        var extent = Vector3.Max(max - min, new Vector3(1));
        double gap = 12, top = 26, bottom = LegendHeight + 8;
        double w = (size.Width - gap * 3) / 2, h = size.Height - top - bottom;
        if (w < 40 || h < 40)
            return;
        var panels = new List<(Rect, Func<Vector3, Point>, int)>();
        for (int view = 0; view < 2; view++)
        {
            var area = new Rect(gap + view * (w + gap), top, w, h);
            context.FillRectangle(PanelBack, area);
            Caption(context, view == 0 ? "Спереди: X →, Y ↑ (см)" : "Сбоку: Z →, Y ↑ (см)", new Point(area.X + 4, area.Y - 19), Colors.Silver, 12);
            float ax = view == 0 ? extent.X : extent.Z;
            double scale = Math.Min((area.Width - 30) / ax, (area.Height - 30) / extent.Y);
            float cx = view == 0 ? (min.X + max.X) / 2 : (min.Z + max.Z) / 2, cy = (min.Y + max.Y) / 2;
            var mid = area.Center;
            int axis = view == 0 ? 0 : 2;
            Func<Vector3, Point> map = v => new Point(mid.X + ((axis == 0 ? v.X : v.Z) - cx) * scale, mid.Y - (v.Y - cy) * scale);
            panels.Add((area, map, axis));
            using (context.PushClip(area))
            {
                DrawMesh(context, map);
                DrawBodies(context, map, scale, extent.Y);
            }
            // floor line: the lowest point of the model, where it would stand
            var f0 = map(new Vector3(min.X, min.Y, min.Z));
            context.DrawLine(new Pen(new SolidColorBrush(Color.FromArgb(0x60, 0xFF, 0xFF, 0xFF)), 1, DashStyle.Dash),
                new Point(area.Left, f0.Y), new Point(area.Right, f0.Y));
        }
        _panels = panels.ToArray();
        DrawLegend(context, new Rect(0, size.Height - LegendHeight, size.Width, LegendHeight));
    }

    private void DrawMesh(DrawingContext context, Func<Vector3, Point> map)
    {
        if (_mesh == null)
            return;
        int total = _mesh.TriangleCount, step = Math.Max(1, total / MaxTriangles);
        var byColour = new Dictionary<Color, StreamGeometryContext>();
        var geometries = new Dictionary<Color, StreamGeometry>();
        int k = 0;
        foreach (var part in _mesh.Parts)
        foreach (var s in part.Surfaces)
        {
            var colour = ToColour(PhysicsMaterials.Of(_codeOfMaterial?.Invoke(s.Material) ?? "").Colour, 0x55);
            if (!byColour.TryGetValue(colour, out var g))
            {
                var geo = new StreamGeometry();
                geometries[colour] = geo;
                g = geo.Open();
                byColour[colour] = g;
            }
            for (int i = 0; i + 2 < s.Indices.Length; i += 3, k++)
            {
                if (k % step != 0)
                    continue;
                var a = map(Vector3.Transform(s.Positions[s.Indices[i]], part.World));
                var b = map(Vector3.Transform(s.Positions[s.Indices[i + 1]], part.World));
                var c = map(Vector3.Transform(s.Positions[s.Indices[i + 2]], part.World));
                g.BeginFigure(a, false);
                g.LineTo(b);
                g.LineTo(c);
                g.EndFigure(true);
                DrawnTriangles++;
            }
        }
        foreach (var (colour, g) in byColour)
        {
            g.Dispose();
            context.DrawGeometry(null, new Pen(new SolidColorBrush(colour), 0.7), geometries[colour]);
        }
    }

    private void DrawBodies(DrawingContext context, Func<Vector3, Point> map, double scale, float height)
    {
        if (_model == null)
            return;
        var main = ToColour(PhysicsMaterials.Of(_mainCode).Colour, 0xFF);
        for (int b = 0; b < _model.Parts.Count && b < _bodies.Length; b++)
        {
            var part = _model.Parts[b];
            var body = _bodies[b];
            bool chosen = b == _selected || _model.Parts.Count == 1;
            byte alpha = chosen ? (byte)0xC0 : (byte)0x50;
            var ring = new Pen(new SolidColorBrush(Color.FromArgb(alpha, main.R, main.G, main.B)), chosen ? 1.1 : 0.8);
            var fill = new SolidColorBrush(Color.FromArgb(chosen ? (byte)0x1C : (byte)0x0C, main.R, main.G, main.B));
            foreach (var s in body.Spheres)
            {
                double r = Math.Max(1.5, s.Radius * scale);
                context.DrawEllipse(fill, ring, map(part.ToModel(s.Centre)), r, r);
                DrawnSpheres++;
            }
            // the body's frame: the box round its spheres in the node's axes (the game builds it from them, FUN_10008b1c0)
            if (body.SphereBounds is { } sb)
            {
                var framePen = new Pen(new SolidColorBrush(Color.FromArgb(chosen ? (byte)0xB0 : (byte)0x40, BoundsColour.R, BoundsColour.G, BoundsColour.B)), 1, DashStyle.Dot);
                var corners = BoxCorners(sb.Min, sb.Max).Select(c => map(part.ToModel(c))).ToArray();
                foreach (var (i, j) in BoxEdges)
                    context.DrawLine(framePen, corners[i], corners[j]);
                DrawnFrames++;
                if (chosen)
                {
                    var size = BodySize(body, part.NodeToModel)!.Value;
                    double minY = corners.Min(c => c.Y);
                    var top = corners.Where(c => c.Y < minY + 1).OrderBy(c => c.X).First();
                    Caption(context, $"{size.X:0.#} × {size.Y:0.#} × {size.Z:0.#} см", top + new Point(2, -17), BoundsColour, 11);
                }
            }
            // the four particles and their tetrahedron
            var pts = body.Particles.Select(p => map(part.ToModel(p))).ToArray();
            var tetra = new Pen(new SolidColorBrush(Color.FromArgb(chosen ? (byte)0xC0 : (byte)0x50, ParticleColour.R, ParticleColour.G, ParticleColour.B)), 1.2, DashStyle.Dash);
            for (int i = 0; i < 4; i++)
            for (int j = i + 1; j < 4; j++)
                context.DrawLine(tetra, pts[i], pts[j]);
            if (chosen)
            {
                for (int i = 0; i < 4; i++)
                {
                    context.DrawEllipse(new SolidColorBrush(ParticleColour), null, pts[i], 4, 4);
                    Caption(context, $"{body.Share(i) * 100:0}%", pts[i] + new Point(6, -8), ParticleColour, 11);
                }
            }
            // links: pins and ropes at the body's point, slides with their line
            for (int li = 0; li < body.Links.Count; li++)
            {
                var l = body.Links[li];
                var a = map(part.ToModel(l.A));
                if (chosen && l.IsRope)
                {
                    // the rope: its support point, the line to it and, for the chosen link, the sphere the body's point stays in
                    var support = map(part.Support(l.B));
                    var ropeBrush = new SolidColorBrush(Color.FromArgb(li == _selectedLink ? (byte)0xFF : (byte)0x90, PinColour.R, PinColour.G, PinColour.B));
                    var ropePen = new Pen(ropeBrush, li == _selectedLink ? 1.6 : 1, DashStyle.Dot);
                    context.DrawLine(ropePen, a, support);
                    context.DrawLine(new Pen(ropeBrush, 1.6), support + new Point(-5, -5), support + new Point(5, 5));
                    context.DrawLine(new Pen(ropeBrush, 1.6), support + new Point(-5, 5), support + new Point(5, -5));
                    if (li == _selectedLink)
                    {
                        double r = l.MaxDistance * scale;
                        context.DrawEllipse(null, new Pen(ropeBrush, 1.2, DashStyle.Dash), support, r, r);
                        Caption(context, $"трос {l.MaxDistance:0.#} см", support + new Point(7, 2), PinColour, 11);
                        DrawnRopeZones++;
                    }
                }
                var pen = new Pen(new SolidColorBrush(PinColour), 1.6);
                if (l.IsPin)
                    context.DrawRectangle(new SolidColorBrush(PinColour), null, new Rect(a.X - 4, a.Y - 4, 8, 8));
                else
                    context.DrawEllipse(null, pen, a, 6, 6);
                if (l.Axis is { } axis && axis.LengthSquared() > 1e-6f)
                {
                    var dir = Vector3.TransformNormal(Vector3.Normalize(axis), part.SupportToModel) * (height * 0.6f);
                    var p0 = map(part.ToModel(l.A) - dir);
                    var p1 = map(part.ToModel(l.A) + dir);
                    context.DrawLine(new Pen(new SolidColorBrush(AxisColour), 1.4, DashStyle.Dash), p0, p1);
                }
            }
            // centre of mass and the pull of gravity
            var com = map(part.ToModel(body.CentreOfMass));
            var comPen = new Pen(new SolidColorBrush(chosen ? ComColour : Color.FromArgb(0x90, ComColour.R, ComColour.G, ComColour.B)), chosen ? 2 : 1.2);
            context.DrawEllipse(null, comPen, com, 7, 7);
            context.DrawLine(comPen, com + new Point(-11, 0), com + new Point(11, 0));
            context.DrawLine(comPen, com + new Point(0, -11), com + new Point(0, 11));
            if (chosen)
            {
                double len = Math.Clamp(height * scale * 0.25, 24, 70);
                var end = com + new Point(0, len);
                context.DrawLine(comPen, com + new Point(0, 9), end);
                context.DrawLine(comPen, end, end + new Point(-5, -8));
                context.DrawLine(comPen, end, end + new Point(5, -8));
                Caption(context, $"{FormatMass(body.Mass)}", com + new Point(10, 4), ComColour, 12);
            }
        }
    }

    private void DrawLegend(DrawingContext context, Rect area)
    {
        context.FillRectangle(new SolidColorBrush(Color.FromRgb(0x1E, 0x1D, 0x1C)), area);
        double x = area.X + 12, y = area.Y + 8;
        void Item(Color c, string text, Action<Point> mark)
        {
            var ft = Text(text, Colors.Gainsboro, 12);
            // a new line when this one would not fit whole
            if (x > area.X + 12 && x + 18 + ft.Width > area.Right - 8)
            {
                x = area.X + 12;
                y += 22;
            }
            mark(new Point(x + 7, y + 8));
            context.DrawText(ft, new Point(x + 18, y));
            x += 18 + ft.Width + 22;
        }
        var main = PhysicsMaterials.Of(_mainCode);
        Item(ToColour(main.Colour, 0xFF), $"шары столкновений ({main.Russian})", p => context.DrawEllipse(null, new Pen(new SolidColorBrush(ToColour(main.Colour, 0xFF)), 1.2), p, 6, 6));
        Item(ComColour, "центр масс", p =>
        {
            var pen = new Pen(new SolidColorBrush(ComColour), 1.6);
            context.DrawEllipse(null, pen, p, 5, 5);
            context.DrawLine(pen, p + new Point(0, 5), p + new Point(0, 9));
        });
        Item(ParticleColour, "4 частицы тела", p => context.DrawEllipse(new SolidColorBrush(ParticleColour), null, p, 4, 4));
        Item(PinColour, "шарнир (□) / трос (○; крестик — опора, круг — куда достаёт)", p => context.DrawRectangle(new SolidColorBrush(PinColour), null, new Rect(p.X - 4, p.Y - 4, 8, 8)));
        Item(BoundsColour, "рамка тела", p => context.DrawRectangle(null, new Pen(new SolidColorBrush(BoundsColour), 1.4), new Rect(p.X - 6, p.Y - 5, 12, 10)));
        Item(AxisColour, "ось скольжения", p => context.DrawLine(new Pen(new SolidColorBrush(AxisColour), 1.6, DashStyle.Dash), p + new Point(-7, 0), p + new Point(7, 0)));
        Item(Colors.Gray, "сетка: цвет — её материал", p => context.DrawLine(new Pen(Brushes.Gray, 1), p + new Point(-7, 4), p + new Point(7, -4)));
    }

    /// <summary>The 8 corners of a box (bit 0 — x, bit 1 — y, bit 2 — z at the maximum).</summary>
    public static Vector3[] BoxCorners(Vector3 min, Vector3 max) =>
        Enumerable.Range(0, 8).Select(i => new Vector3((i & 1) == 0 ? min.X : max.X, (i & 2) == 0 ? min.Y : max.Y, (i & 4) == 0 ? min.Z : max.Z)).ToArray();

    /// <summary>The 12 edges of <see cref="BoxCorners"/>.</summary>
    public static readonly (int, int)[] BoxEdges = [(0, 1), (2, 3), (4, 5), (6, 7), (0, 2), (1, 3), (4, 6), (5, 7), (0, 4), (1, 5), (2, 6), (3, 7)];

    /// <summary>The size of a body's frame along its node's axes, in model centimetres; null — no spheres.</summary>
    public static Vector3? BodySize(PhysicsBody body, Matrix4x4 nodeToModel)
    {
        if (body.SphereBounds is not { } sb)
            return null;
        var d = sb.Max - sb.Min;
        return new Vector3(d.X * new Vector3(nodeToModel.M11, nodeToModel.M12, nodeToModel.M13).Length(),
            d.Y * new Vector3(nodeToModel.M21, nodeToModel.M22, nodeToModel.M23).Length(),
            d.Z * new Vector3(nodeToModel.M31, nodeToModel.M32, nodeToModel.M33).Length());
    }

    public static string FormatMass(float mass) =>
        !float.IsFinite(mass) ? "неподвижно" : mass >= 1 ? $"{mass.ToString("0.##", CultureInfo.InvariantCulture)} кг" : $"{(mass * 1000).ToString("0.#", CultureInfo.InvariantCulture)} г";

    public static Color ToColour(Vector3 c, byte alpha) =>
        Color.FromArgb(alpha, (byte)Math.Clamp(c.X * 255, 0, 255), (byte)Math.Clamp(c.Y * 255, 0, 255), (byte)Math.Clamp(c.Z * 255, 0, 255));

    private static FormattedText Text(string text, Color colour, double size) =>
        new(Tongue.T(text), CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(GameLook.Font ?? FontFamily.Default), size, new SolidColorBrush(colour));

    private static void Caption(DrawingContext context, string text, Point at, Color colour, double size) =>
        context.DrawText(Text(text, colour, size), at);
}
