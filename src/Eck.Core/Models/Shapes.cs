using System.Numerics;

namespace Eck.Core.Models;

/// <summary>The simple shapes of the kit.</summary>
public static class ShapeKind
{
    public const string Box = "box", Ramp = "ramp", Stairs = "stairs", Column = "column", Wall = "wall";

    public static readonly IReadOnlyList<(string Kind, string Title, string Hint)> All =
    [
        (Box, "Коробка или плита", "Ящик, тумба, плита перекрытия, помост: ширина, высота, глубина"),
        (Stairs, "Лестница", "Сплошная лестница из ступеней по размеру: ширина, подъём, длина, число ступеней"),
        (Ramp, "Пандус", "Наклонный въезд: ширина, подъём, длина"),
        (Wall, "Стена с проёмом", "Стена с дверью, аркой или окном: проём — на свой размер"),
        (Column, "Колонна", "Круглая колонна или диск: диаметр и высота"),
    ];

    public static string Title(string kind) => All.FirstOrDefault(s => s.Kind == kind).Title ?? kind;
}

/// <summary>
/// The sizes of a simple shape, centimetres. Which of them count depends on <see cref="Kind"/>:
/// <see cref="Steps"/> — stairs, <see cref="Opening"/>… — a wall; a column takes <see cref="Width"/> for its diameter.
/// </summary>
public sealed record ShapeSizes
{
    public string Kind { get; init; } = ShapeKind.Box;
    public float Width { get; init; } = 100;
    public float Height { get; init; } = 100;
    public float Depth { get; init; } = 100;
    public int Steps { get; init; }
    /// <summary>The opening of a wall: its width and height, how high it starts (0 — a door), round at the top.</summary>
    public float Opening { get; init; }
    public float OpeningHeight { get; init; }
    public float OpeningFrom { get; init; }
    public bool Round { get; init; }

    public const float Least = 1, Most = 5000;
    public const int MostSteps = 200;

    /// <summary>The sizes a new shape starts with: a stair to a floor 3 m up, a wall of the game's cell (6 m).</summary>
    public static ShapeSizes Default(string kind) => kind switch
    {
        ShapeKind.Ramp => new() { Kind = kind, Width = 150, Height = 100, Depth = 300 },
        ShapeKind.Stairs => new() { Kind = kind, Width = 150, Height = 300, Depth = 450, Steps = 15 },
        ShapeKind.Column => new() { Kind = kind, Width = 60, Height = 300, Depth = 60 },
        ShapeKind.Wall => new() { Kind = kind, Width = 600, Height = 300, Depth = 40, Opening = 120, OpeningHeight = 220 },
        _ => new() { Kind = ShapeKind.Box, Width = 100, Height = 100, Depth = 100 },
    };

    /// <summary>What is wrong with the sizes, for the user; null — a shape can be made.</summary>
    public string? Problem()
    {
        if (ShapeKind.All.All(s => s.Kind != Kind))
            return $"Формы «{Kind}» комплект не знает";
        foreach (var (what, size) in new[] { (Kind == ShapeKind.Column ? "Диаметр" : "Ширина", Width), ("Высота", Height), (Kind is ShapeKind.Ramp or ShapeKind.Stairs ? "Длина" : "Глубина", Depth) })
            if (!float.IsFinite(size) || size < Least || size > Most)
                return $"{what}: от {Least:0} до {Most:0} см";
        if (Kind == ShapeKind.Stairs && Steps is < 1 or > MostSteps)
            return $"Ступеней: от 1 до {MostSteps}";
        if (Kind == ShapeKind.Wall && Opening > 0)
        {
            if (Opening > Width - 2)
                return "Проём шире стены";
            if (OpeningHeight <= 0 || OpeningFrom < 0 || OpeningFrom + OpeningHeight > Height - 1)
                return "Проём выше стены: сверху нужен хотя бы сантиметр";
            if (Round && OpeningHeight < Opening / 2)
                return "Круглый верх не помещается: проём должен быть не ниже половины своей ширины";
        }
        return null;
    }

    /// <summary>«лестница 150 × 300 × 450 см, ступеней 15».</summary>
    public string Describe() => Kind == ShapeKind.Column
        ? $"{ShapeKind.Title(Kind).ToLowerInvariant()}: диаметр {Width:0.#}, высота {Height:0.#} см"
        : $"{ShapeKind.Title(Kind).ToLowerInvariant()}: {Width:0.#} × {Height:0.#} × {Depth:0.#} см" +
          (Kind == ShapeKind.Stairs ? $", ступеней {Steps}" : Kind == ShapeKind.Wall && Opening > 0 ? $", проём {Opening:0.#} × {OpeningHeight:0.#}" : "");
}

/// <summary>
/// Simple shapes of the kit (spec §5.2 «Создание простых примитивов», 0.9.48): the middle of the bottom at the origin,
/// two materials — <see cref="Sides"/> and <see cref="Top"/>; texture coordinates in centimetres (the material's own
/// repeat scales them), pictures upright on the sides.
/// </summary>
public static class Shapes
{
    /// <summary>The materials of a shape by their places.</summary>
    public const int Sides = 0, Top = 1;
    public static readonly IReadOnlyList<string> Slots = ["Бока", "Верх"];

    public static SourceModel Build(ShapeSizes s)
    {
        if (s.Problem() is { } bad)
            throw new ArgumentException(bad);
        var m = new SourceModel { CentimetresPerUnit = 1, Up = 'y', Name = s.Kind };
        foreach (var slot in Slots)
            m.Materials.Add(new SourceMaterial { Name = slot });
        float x = s.Width / 2, y = s.Height, z = s.Depth / 2;
        switch (s.Kind)
        {
            case ShapeKind.Ramp:
                Ramp(m, x, y, z);
                break;
            case ShapeKind.Stairs:
                Stairs(m, x, y, z, s.Steps);
                break;
            case ShapeKind.Column:
                Column(m, x, y);
                break;
            case ShapeKind.Wall when s.Opening > 0:
                Wall(m, s);
                break;
            default:
                Box(m, new Vector3(-x, 0, -z), new Vector3(x, y, z));
                break;
        }
        return m;
    }

    private static void Box(SourceModel m, Vector3 a, Vector3 b)
    {
        Vector3 P(float x, float y, float z) => new(x, y, z);
        Face(m, Sides, P(a.X, a.Y, b.Z), P(b.X, a.Y, b.Z), P(b.X, b.Y, b.Z), P(a.X, b.Y, b.Z));
        Face(m, Sides, P(b.X, a.Y, a.Z), P(a.X, a.Y, a.Z), P(a.X, b.Y, a.Z), P(b.X, b.Y, a.Z));
        Face(m, Sides, P(b.X, a.Y, b.Z), P(b.X, a.Y, a.Z), P(b.X, b.Y, a.Z), P(b.X, b.Y, b.Z));
        Face(m, Sides, P(a.X, a.Y, a.Z), P(a.X, a.Y, b.Z), P(a.X, b.Y, b.Z), P(a.X, b.Y, a.Z));
        Face(m, Top, P(a.X, b.Y, b.Z), P(b.X, b.Y, b.Z), P(b.X, b.Y, a.Z), P(a.X, b.Y, a.Z));
        Face(m, Sides, P(a.X, a.Y, a.Z), P(b.X, a.Y, a.Z), P(b.X, a.Y, b.Z), P(a.X, a.Y, b.Z));
    }

    /// <summary>Up from the front (+Z) to the back.</summary>
    private static void Ramp(SourceModel m, float x, float y, float z)
    {
        Vector3 a = new(-x, 0, z), b = new(x, 0, z), c = new(x, 0, -z), d = new(-x, 0, -z), e = new(x, y, -z), f = new(-x, y, -z);
        Face(m, Top, a, b, e, f);
        Face(m, Sides, c, d, f, e);
        Face(m, Sides, b, c, e);
        Face(m, Sides, d, a, f);
        Face(m, Sides, d, c, b, a);
    }

    private static void Stairs(SourceModel m, float x, float y, float z, int steps)
    {
        float rise = y / steps, run = 2 * z / steps;
        for (int i = 0; i < steps; i++)
        {
            float front = z - i * run, back = front - run, low = i * rise, high = low + rise;
            // the riser, the tread, the slice of both sides under the tread
            Face(m, Sides, new(-x, low, front), new(x, low, front), new(x, high, front), new(-x, high, front));
            Face(m, Top, new(-x, high, front), new(x, high, front), new(x, high, back), new(-x, high, back));
            Face(m, Sides, new(x, 0, front), new(x, 0, back), new(x, high, back), new(x, high, front));
            Face(m, Sides, new(-x, 0, back), new(-x, 0, front), new(-x, high, front), new(-x, high, back));
        }
        Face(m, Sides, new(x, 0, -z), new(-x, 0, -z), new(-x, y, -z), new(x, y, -z));
        Face(m, Sides, new(-x, 0, -z), new(x, 0, -z), new(x, 0, z), new(-x, 0, z));
    }

    private static void Column(SourceModel m, float r, float y)
    {
        // as many sides as keep the outline round: 16 for a pole, 48 for a tower
        int n = Math.Clamp((int)MathF.Round(MathF.Sqrt(r)) * 4, 16, 48);
        var ring = Enumerable.Range(0, n).Select(i => (MathF.Sin(i * MathF.Tau / n), MathF.Cos(i * MathF.Tau / n))).ToArray();
        // the picture goes round a whole number of times when its repeat is a whole share of the length: the seam stays small
        float length = MathF.Tau * r;
        for (int i = 0; i < n; i++)
        {
            var (s0, c0) = ring[i];
            var (s1, c1) = ring[(i + 1) % n];
            float u0 = length * i / n, u1 = length * (i + 1) / n;
            Add(m, Sides, [new(s0 * r, 0, c0 * r), new(s1 * r, 0, c1 * r), new(s1 * r, y, c1 * r), new(s0 * r, y, c0 * r)],
                [new(u0, 0), new(u1, 0), new(u1, y), new(u0, y)], [new(s0, 0, c0), new(s1, 0, c1), new(s1, 0, c1), new(s0, 0, c0)]);
        }
        Face(m, Top, ring.Select(p => new Vector3(p.Item1 * r, y, p.Item2 * r)).ToArray());
        Face(m, Sides, ring.Reverse().Select(p => new Vector3(p.Item1 * r, 0, p.Item2 * r)).ToArray());
    }

    private static void Wall(SourceModel m, ShapeSizes s)
    {
        float x = s.Width / 2, y = s.Height, z = s.Depth / 2, w = s.Opening / 2, from = s.OpeningFrom, to = from + s.OpeningHeight;
        // the edge of the opening from its lower right corner up, over and down (seen from the front)
        var edge = new List<Vector2> { new(w, from) };
        if (s.Round)
        {
            const int arc = 16;
            for (int i = 0; i <= arc; i++)
            {
                float a = MathF.PI * i / arc;
                edge.Add(new Vector2(MathF.Cos(a) * w, to - w + MathF.Sin(a) * w));
            }
        }
        else
        {
            edge.Add(new Vector2(w, to));
            edge.Add(new Vector2(-w, to));
        }
        edge.Add(new Vector2(-w, from));
        for (int i = edge.Count - 1; i > 0; i--)
            if (Vector2.DistanceSquared(edge[i], edge[i - 1]) < 1e-6f)
                edge.RemoveAt(i);
        void Both(params Vector2[] p)
        {
            Face(m, Sides, p.Select(q => new Vector3(q.X, q.Y, z)).ToArray());
            Face(m, Sides, p.Reverse().Select(q => new Vector3(q.X, q.Y, -z)).ToArray());
        }
        Both(new(-x, 0), new(-w, 0), new(-w, y), new(-x, y));
        Both(new(w, 0), new(x, 0), new(x, y), new(w, y));
        if (from > 0)
            Both(new(-w, 0), new(w, 0), new(w, from), new(-w, from));
        // over the opening: one strip from the edge to the top for every step of the edge
        var over = edge.Where((p, i) => i > 0 && i < edge.Count - 1).ToList();
        for (int i = 0; i + 1 < over.Count; i++)
        {
            var (right, left) = (over[i], over[i + 1]);
            if (right.X - left.X > 1e-4f)
                Both(new(left.X, left.Y), new(right.X, right.Y), new(right.X, y), new(left.X, y));
        }
        // the ends, the top and the bottom of the wall
        Face(m, Sides, new(x, 0, z), new(x, 0, -z), new(x, y, -z), new(x, y, z));
        Face(m, Sides, new(-x, 0, -z), new(-x, 0, z), new(-x, y, z), new(-x, y, -z));
        Face(m, Top, new(-x, y, z), new(x, y, z), new(x, y, -z), new(-x, y, -z));
        foreach (var (l, r) in from > 0 ? new[] { (-x, x) } : [(-x, -w), (w, x)])
            Face(m, Sides, new(l, 0, -z), new(r, 0, -z), new(r, 0, z), new(l, 0, z));
        // the inside of the opening
        for (int i = 0; i + 1 < edge.Count; i++)
        {
            var (a, b) = (edge[i], edge[i + 1]);
            Face(m, Sides, new(a.X, a.Y, -z), new(a.X, a.Y, z), new(b.X, b.Y, z), new(b.X, b.Y, -z));
        }
        if (from > 0)
            Face(m, Top, new(-w, from, z), new(w, from, z), new(w, from, -z), new(-w, from, -z));
    }

    /// <summary>A flat face, corners counter-clockwise from its front; the picture lies on it in centimetres.</summary>
    private static void Face(SourceModel m, int material, params Vector3[] p)
    {
        var normal = Vector3.Zero;
        for (int i = 0; i < p.Length; i++)
        {
            var (a, b) = (p[i], p[(i + 1) % p.Length]);
            normal += new Vector3((a.Y - b.Y) * (a.Z + b.Z), (a.Z - b.Z) * (a.X + b.X), (a.X - b.X) * (a.Y + b.Y));
        }
        normal = Vector3.Normalize(normal);
        // upright on walls, along x and z on floors
        var up = MathF.Abs(normal.Y) > 0.999f ? new Vector3(0, 0, -MathF.Sign(normal.Y)) : Vector3.Normalize(Vector3.UnitY - normal * normal.Y);
        var side = Vector3.Cross(up, normal);
        Add(m, material, p, p.Select(q => new Vector2(Vector3.Dot(q, side), Vector3.Dot(q, up))).ToArray(), Enumerable.Repeat(normal, p.Length).ToArray());
    }

    private static void Add(SourceModel m, int material, Vector3[] p, Vector2[] uv, Vector3[] normals)
    {
        var corners = new List<SourceCorner>();
        for (int i = 0; i < p.Length; i++)
        {
            m.Positions.Add(p[i]);
            m.Uvs.Add(uv[i]);
            m.Normals.Add(normals[i]);
            corners.Add(new SourceCorner(m.Positions.Count - 1, m.Uvs.Count - 1, m.Normals.Count - 1));
        }
        m.AddPolygon(corners, material);
    }
}
