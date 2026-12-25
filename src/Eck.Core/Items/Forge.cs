using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;
using Eck.Core.Characters;
using Eck.Core.Formats.Rfc;
using Eck.Core.Models;

namespace Eck.Core.Items;

/// <summary>What a material group of a weapon came out as: the material (<see cref="ProcMaterials"/>), its gloss 0…1, the dye.</summary>
public readonly record struct ForgedMaterial(int Material, float Gloss, int Colour)
{
    /// <summary>The number of a second layer over this one, seen through the emblem <see cref="Pattern"/>; 0 — none.</summary>
    public int Second { get; init; }
    public int Pattern { get; init; }
}

/// <summary>
/// One weapon of a recipe: the piece chosen for every slot (from 1; 0 — the slot is empty), how each slot varies
/// (three draws −1…1 for its <see cref="FactoryPart.Changes"/>), its random turn, the materials, the state.
/// </summary>
public sealed record ForgedWeapon(int[] Choices, Vector3[] Draws, float[] Turns, IReadOnlyList<ForgedMaterial> Materials,
    float Quality, float Wear, float Dirt, uint PatternSeed)
{
    /// <summary>The game picks such a weapon anew each time it makes the item; this is one of those it may come to.</summary>
    public bool Example { get; init; }
    /// <summary>The seed the pieces come from (<see cref="PatternSeed"/> — the second one).</summary>
    public uint FirstSeed { get; init; }

    /// <summary>Weapons with the same key look the same.</summary>
    public string Key => string.Create(CultureInfo.InvariantCulture,
        $"{string.Join(",", Choices)}|{string.Join(",", Draws.Select(d => string.Create(CultureInfo.InvariantCulture, $"{d.X:F4}/{d.Y:F4}/{d.Z:F4}")))}|" +
        $"{string.Join(",", Turns.Select(t => t.ToString("F3", CultureInfo.InvariantCulture)))}|" +
        $"{string.Join(",", Materials.Select(m => string.Create(CultureInfo.InvariantCulture, $"{m.Material}:{m.Gloss}:{m.Colour}:{m.Second}:{m.Pattern}")))}|" +
        $"{Quality:F3},{Wear:F3},{Dirt:F3},{PatternSeed}");
}

/// <summary>A material layer of a piece: through which mask picture of it (1…4), and the layer over it, if any.</summary>
public readonly record struct ForgedLayer(int Mask, ForgedMaterial Material, ForgedMaterial? Over);

/// <summary>A piece's pictures in the weapon's: <see cref="Model"/> with d, n, m1… of ComponentTex.rpk, their place, its layers.</summary>
public sealed record ForgedSheet(string Model, bool Cut, bool Masked, bool Relief, Vector2 Offset, Vector2 Scale, float Width, float Stretch,
    IReadOnlyList<ForgedLayer> Layers);

/// <summary>The weapon's mesh, ready to draw: one surface, the pieces' pictures share one sheet.</summary>
public sealed record ForgedMesh(Vector3[] Positions, Vector3[] Normals, Vector2[] Uvs, int[] Indices, IReadOnlyList<string> Pieces);

/// <summary>
/// The game's smithy (0.9.46): which weapon of a recipe an item is, its mesh and how its pieces are painted [VERIFIED:
/// code FUN_10020ac10 (making), FUN_10020d470, FUN_10020cb90, FUN_10020d820 (the choice), FUN_10020df30 (the mesh),
/// FUN_10020b840…FUN_10020c9b0 (the changes), FUN_10020fb80 (the pictures), FUN_1001ee7b0 (what is drawn at random)].
/// The item's part 0x4000: +0 flags (bits 28, 29 — the choice is stored), +4, +8 — two seeds, +0xc — quality, wear, dirt
/// and how far they may go, +0x10 — four materials of 8 bytes, +0x50 — the pieces.
/// </summary>
public static class Forge
{
    public const int PartSize = 0x58;
    private const uint Stored = 0x10000000, StoredOld = 0x20000000;
    private const int MaterialsAt = 0x10, NumbersAt = 0x30, PiecesAt = 0x50;

    private static readonly int[] Rarity = [100, 50, 20, 10];
    private static readonly int[] Gloss = [3, 7, 11, 15];
    /// <summary>Materials by number → the rule their colour is drawn by (0x1002e9420).</summary>
    private static readonly byte[] ColourRule = [0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 4, 4, 4, 5, 6, 4, 7, 7, 8, 9, 9, 1, 16, 17, 18];
    /// <summary>Emblems used as patterns (0x1002ea9c0).</summary>
    private static readonly byte[] Patterns =
    [
        1, 2, 4, 5, 6, 7, 9, 10, 11, 12, 8, 13, 14, 17, 19, 20, 22, 23, 24, 26, 27, 28, 29, 30, 31, 32, 33, 34, 35, 36, 39, 43, 44, 45, 46, 47, 48, 49, 50, 51,
    ];

    /// <summary>The game draws the look (and the state within its bounds) anew when it makes the item (FUN_1001017d0).</summary>
    public static bool DrawnAnew(ReadOnlySpan<byte> part) =>
        part.Length < PartSize || BinaryPrimitives.ReadUInt32LittleEndian(part[4..]) == 0 || BinaryPrimitives.ReadUInt32LittleEndian(part[8..]) == 0 || part[15] != 0;

    /// <summary>
    /// The weapon an item's part 0x4000 stands for. <paramref name="example"/> — the seed for one the game would pick
    /// itself: a stable number of the item, so that the same item always looks the same in the editor.
    /// </summary>
    public static ForgedWeapon Look(FactoryRecipe recipe, ReadOnlySpan<byte> part, uint example)
    {
        uint flags = 0, a = 0, b = 0;
        float quality = 0.5f, wear = 0f, dirt = 0f;
        bool anew = DrawnAnew(part);
        if (part.Length >= PartSize)
        {
            flags = BinaryPrimitives.ReadUInt32LittleEndian(part);
            a = BinaryPrimitives.ReadUInt32LittleEndian(part[4..]);
            b = BinaryPrimitives.ReadUInt32LittleEndian(part[8..]);
            byte spread = part[15];
            quality = Typical(part[12], Spread(spread & 7));
            wear = Typical(part[13], Spread(spread >> 3 & 7));
            dirt = Typical(part[14], Spread(spread >> 6));
        }
        if (a == 0)
        {
            a = b = example == 0 ? 1 : example;
            flags &= ~(Stored | StoredOld);
        }
        if (b == 0)
            b = a;
        int n = recipe.Parts.Count;
        var choices = new int[n];
        var draws = new Vector3[n];
        var turns = new float[n];
        var materials = new List<ForgedMaterial>();
        var first = new GameRandom(a);
        var second = new GameRandom(b);
        const float round = MathF.PI * 2;
        if ((flags & StoredOld) != 0)
        {
            StoredPieces(recipe, part, choices);
            uint excluded = 0;
            for (int i = 0; i < n; i++)
            {
                if (!Filled(recipe.Parts[i], i, excluded, first.Next()))
                    continue;
                first.Next();
                if (choices[i] > 0)
                    excluded |= recipe.Parts[i].Variants[choices[i] - 1].Excludes;
                float x = first.Signed(), y = first.Signed();
                draws[i] = new Vector3(x, y, first.Signed());
            }
            StoredMaterials(recipe, part, materials, seconds: false);
            for (int i = 0; i < n; i++)
                turns[i] = first.Signed() * round;
        }
        else
        {
            for (int i = 0; i < n; i++)
                turns[i] = second.Signed() * round;
            for (int i = 0; i < n; i++)
                for (int k = 0; k < 3; k++)
                {
                    float x = first.Signed(), y = second.Signed();
                    float share = recipe.Parts[i].Changes[k].Second;
                    draws[i][k] = y * share + (1f - share) * x;
                }
            if ((flags & Stored) != 0)
            {
                StoredPieces(recipe, part, choices);
                StoredMaterials(recipe, part, materials, seconds: true);
            }
            else
            {
                Pick(recipe, ref first, choices);
                PickMaterials(recipe, ref first, quality, materials);
            }
        }
        return new ForgedWeapon(choices, draws, turns, materials, quality, wear, dirt, b) { Example = anew, FirstSeed = a };
    }

    /// <summary>How far a state may go (FUN_100101070…): three bits — 0, 1/8, then quarters.</summary>
    private static float Spread(int bits) => bits < 2 ? bits * 0.125f : (bits - 1) * 0.25f;

    /// <summary>The middle of what the game may draw for a state (FUN_1001ed9c0 with an even draw).</summary>
    private static float Typical(byte value, float spread)
    {
        float x = value / 255f;
        if (spread < 1e-6f)
            return x;
        float high = MathF.Min(x + spread, 1f), low = MathF.Max(x - spread, 0f), t = (x - low) / (high - low);
        return (high - low) * ((1f - t) * (1f - MathF.Sqrt(0.5f)) + MathF.Sqrt(0.5f) * t) + low;
    }

    private static bool Filled(FactoryPart slot, int index, uint excluded, float draw) =>
        slot.Variants.Count > 0 && (excluded >> (index & 31) & 1) == 0 && (slot.Chance > 99 || draw * 100f <= slot.Chance);

    private static void StoredPieces(FactoryRecipe recipe, ReadOnlySpan<byte> part, int[] choices)
    {
        for (int i = 0; i < Math.Min(choices.Length, part.Length - PiecesAt); i++)
            choices[i] = Math.Min((int)part[PiecesAt + i], recipe.Parts[i].Variants.Count);
    }

    private static void StoredMaterials(FactoryRecipe recipe, ReadOnlySpan<byte> part, List<ForgedMaterial> materials, bool seconds)
    {
        int count = Math.Min(recipe.Groups.Count, 4);
        for (int k = 0; k < count && MaterialsAt + 8 * k + 8 <= NumbersAt; k++)
        {
            var m = part.Slice(MaterialsAt + 8 * k, 8);
            bool over = seconds && (m[7] & 0x40) != 0;
            materials.Add(new ForgedMaterial(m[0], ((m[3] & 0xF) + 1) / 16f, m[4]) { Second = over ? count++ : 0, Pattern = m[2] });
        }
    }

    /// <summary>A piece for every slot, by weight; pieces that go only together, slots a piece leaves empty.</summary>
    private static void Pick(FactoryRecipe recipe, ref GameRandom random, int[] choices)
    {
        uint excluded = 0;
        int marks = 0;
        for (int i = 0; i < choices.Length; i++)
        {
            var slot = recipe.Parts[i];
            if (!Filled(slot, i, excluded, random.Next()))
                continue;
            float draw = random.Next();
            var fits = slot.Variants.Select(v => (slot.Needs & v.Pair) <= (marks & v.Pair)).ToArray();
            int total = slot.Variants.Where((_, k) => fits[k]).Sum(v => v.Weight), sum = 0;
            for (int k = 0; k < fits.Length; k++)
            {
                if (!fits[k])
                    continue;
                sum += slot.Variants[k].Weight;
                if ((int)(total * draw) >= sum)
                    continue;
                choices[i] = k + 1;
                marks |= slot.Variants[k].Pair;
                excluded |= slot.Variants[k].Excludes;
                break;
            }
        }
    }

    /// <summary>A material for every group: the rarer the less often, those of the weapon's quality first.</summary>
    private static void PickMaterials(FactoryRecipe recipe, ref GameRandom random, float quality, List<ForgedMaterial> materials)
    {
        int count = recipe.Groups.Count;
        var seconds = new List<ForgedMaterial>();
        foreach (var group in recipe.Groups)
        {
            var weights = group.Choices.Select(c =>
            {
                float off = MathF.Abs(quality * 2f - (c.Rarity >> 2 & 3));
                return (int)MathF.Round(Rarity[c.Rarity & 3] * (off < 2f ? 1f - off * 0.5f : 0f));
            }).ToArray();
            int total = weights.Sum(), sum = 0, at = 0;
            float draw = random.Next();
            var choice = default(FactoryChoice);
            for (int k = 0; k < weights.Length; k++)
            {
                sum += weights[k];
                if ((int)(total * draw) >= sum)
                    continue;
                choice = group.Choices[at = k];
                break;
            }
            byte rule = group.Choices.Count > 0 ? group.Choices[at].Rule : (byte)0;
            int colour = rule == 5 ? group.Choices[at].Colour : Colour(choice.Material, (int)MathF.Round(quality * 4f), ref random);
            var made = new ForgedMaterial(choice.Material, (Gloss[choice.Rarity >> 4 & 3] + 1) / 16f, colour);
            if ((rule & 0x40) != 0)
            {
                int pattern = Patterns[random.Below(Patterns.Length)];
                int hue = random.Below(255) & 0xF8, shade = colour & 7;
                shade = shade < 4 ? random.Below(5 - shade) + shade + 3 : random.Below(shade - 2);
                made = made with { Second = count + seconds.Count, Pattern = pattern };
                seconds.Add(new ForgedMaterial(made.Material, made.Gloss, hue | shade & 7));
            }
            materials.Add(made);
        }
        materials.AddRange(seconds);
    }

    /// <summary>A dye drawn by the material's rule (FUN_1001ee350, as the smithy calls it); the grade 0…4 — the quality.</summary>
    private static int Colour(int material, int grade, ref GameRandom random)
    {
        switch (material < ColourRule.Length ? ColourRule[material] : 0)
        {
            case 0:
                return Hue(32, 0, 6f, ref random);
            case 1:
                return random.Next() <= (grade - 1) * 0.25f ? Hue(32, 0, 6f, ref random) : Hue(7, 5, 4f, ref random);
            case 4 or 5:
                return 3;
            case 6:
                return random.Below(3) switch { 0 => 0x4B, 1 => 0x53, _ => 0x3B };
            case 7:
                return Hue(7, 5, 7f, ref random);
            case 8:
                return 4;
            case 9:
                return random.Below(6) switch { 0 => 0x5D, 1 => 0x4C, 2 => 0x35, 3 => 0x0D, 4 => 0x65, _ => 0x6C };
            case 18:
                int hue = random.Below(32);
                return hue * 8 + random.Below(8);
            default:
                return 0;
        }
    }

    /// <summary>One of <paramref name="count"/> hues from <paramref name="from"/> on, dark ones more often.</summary>
    private static int Hue(int count, int from, float spread, ref GameRandom random)
    {
        int hue = random.Below(count) + from;
        float light = random.Next();
        return hue * 8 + 7 - (int)MathF.Round(light * light * spread) & 0xFF;
    }

    /// <summary>
    /// The mesh of the weapon: the pieces changed, turned and put on one another. <paramref name="component"/> gives a
    /// model of Components.rpk by its name; null — the piece is left out.
    /// </summary>
    public static ForgedMesh Mesh(FactoryRecipe recipe, ForgedWeapon look, Func<string, RfcFile?> component)
    {
        int n = recipe.Parts.Count;
        var at = new Vector3[n];
        var low = new Vector3[n];
        var high = new Vector3[n];
        var positions = new List<Vector3>();
        var normals = new List<Vector3>();
        var uvs = new List<Vector2>();
        var indices = new List<int>();
        var pieces = new List<string>();
        int Above(int i) => recipe.Parts[i].Parent - 1 is var p && p >= 0 && p < n ? p : -1;
        for (int i = 0; i < n; i++)
        {
            var part = recipe.Parts[i];
            at[i] = part.Position;
            if (part.IsCut || look.Choices[i] < 1)
                continue;
            var piece = part.Variants[look.Choices[i] - 1];
            if (component(piece.Model)?.Nodes.FirstOrDefault(x => x.Mesh is { HasTriangles: true, PositionStream: not null }) is not { Mesh: { } mesh } node)
                continue;
            var stream = mesh.PositionStream!;
            var points = Enumerable.Range(0, stream.Count).Select(stream.Vec3).ToArray();
            for (int k = 0; k < part.Changes.Count; k++)
                Change(points, part.Changes[k], look.Draws[i][k]);
            (low[i], high[i]) = (node.BoundsCenter - node.BoundsHalf, node.BoundsCenter + node.BoundsHalf);

            // it turns with everything below it that turns
            var turn = part.Rotation;
            if (part.Turns && (piece.Flags & 8) == 0)
                turn.Y += look.Turns[i];
            for (int p = Above(i), guard = 0; p >= 0 && guard < n; p = Above(p), guard++)
                if (recipe.Parts[p].Turns)
                    turn.Y += look.Turns[p];

            // it stands on the nearest filled slot below
            int below = Above(i);
            for (int guard = 0; below >= 0 && look.Choices[below] < 1 && guard < n; guard++)
                below = Above(below);
            var scale = part.Scale;
            if (below >= 0)
            {
                var up = recipe.Parts[below];
                if (part.Attach == 0)
                    at[i].Y += up.Variants[look.Choices[below] - 1].Lift * 0.1f;
                else if (part.Attach < 4)
                    at[i][part.Attach - 1] += low[below][part.Attach - 1];
                else if (part.Attach < 7)
                    at[i][part.Attach - 4] += high[below][part.Attach - 4];
                for (int k = 0; k < up.Changes.Count; k++)
                    if (up.Changes[k].Passes)
                        Change(points, up.Changes[k], look.Draws[below][k]);
                for (int k = 0; k < up.Changes.Count; k++)
                {
                    var c = up.Changes[k];
                    at[i] = Moved(at[i], c, look.Draws[below][k]);
                    if (c.Kind == 1 && c.OneSided)
                        scale *= Along(c.Axis, c.Factor(look.Draws[below][k]));
                }
                at[i] = at[i] * up.Scale + at[below];
            }

            var rotation = Matrix4x4.CreateRotationX(turn.X) * Matrix4x4.CreateRotationZ(turn.Z) * Matrix4x4.CreateRotationY(turn.Y);
            Append(mesh, points, rotation, scale, at[i], part, positions, normals, uvs, indices);
            pieces.Add(piece.Model);
        }
        return new ForgedMesh(positions.ToArray(), normals.ToArray(), uvs.ToArray(), indices.ToArray(), pieces);
    }

    private static void Append(RfcMesh mesh, Vector3[] points, Matrix4x4 rotation, Vector3 scale, Vector3 at, FactoryPart part,
        List<Vector3> positions, List<Vector3> normals, List<Vector2> uvs, List<int> indices)
    {
        int count = mesh.VertexCount, start = positions.Count;
        var pointOf = mesh.List(mesh.PositionStream!.ListId)?.Indices;
        var local = new Vector3[count];
        for (int v = 0; v < count; v++)
            local[v] = (pointOf != null ? pointOf[v] : v) is var k && k < points.Length ? points[k] : Vector3.Zero;
        var smooth = ModelBuilder.SmoothNormals(mesh, local, mesh.List(2)?.Indices ?? pointOf);
        var uv = mesh.UvStream;
        var uvOf = uv == null ? null : mesh.List(uv.ListId)?.Indices;
        var back = new Vector3(Reciprocal(scale.X), Reciprocal(scale.Y), Reciprocal(scale.Z));
        for (int v = 0; v < count; v++)
        {
            positions.Add(Vector3.TransformNormal(local[v], rotation) * scale + at);
            var normal = Vector3.TransformNormal(smooth[v], rotation) * back;
            normals.Add(normal.LengthSquared() > 1e-12f ? Vector3.Normalize(normal) : Vector3.UnitY);
            var t = uv != null && (uvOf != null ? uvOf[v] : v) is var u && u < uv.Count ? uv.Vec2(u) : Vector2.Zero;
            uvs.Add(t * part.UvScale + part.UvOffset);
        }
        bool mirrored = scale.X * scale.Y * scale.Z < 0;
        var groups = mesh.Groups.Count > 0 ? mesh.Groups.Select(g => (g.Material.Text, g.FirstTriangle, g.LastTriangle)) : [("", 0, mesh.TriangleCount - 1)];
        foreach (var (material, first, last) in groups)
        {
            if (material.StartsWith("_null", StringComparison.OrdinalIgnoreCase))
                continue;
            for (int t = Math.Max(0, first); t <= Math.Min(mesh.TriangleCount - 1, last); t++)
            {
                int a = mesh.Triangles[3 * t], b = mesh.Triangles[3 * t + 1], c = mesh.Triangles[3 * t + 2];
                if ((uint)a >= count || (uint)b >= count || (uint)c >= count)
                    continue;
                indices.Add(start + a);
                indices.Add(start + (mirrored ? c : b));
                indices.Add(start + (mirrored ? b : c));
            }
        }
    }

    private static float Reciprocal(float x) => MathF.Abs(x) < 1e-6f ? 0f : 1f / x;

    /// <summary>A slot's change put to the points of a piece (FUN_10020c910 and the five kinds it calls).</summary>
    public static void Change(Vector3[] points, FactoryChange c, float draw)
    {
        int axis = c.Axis - 1;
        bool one = axis is >= 0 and < 3;
        float f = c.Factor(draw);
        switch (c.Kind)
        {
            case 1 when one:
                for (int i = 0; i < points.Length; i++)
                    points[i][axis] = (points[i][axis] - c.At) * f + c.At;
                break;
            case 1:
                var by = Along(c.Axis, f);
                for (int i = 0; i < points.Length; i++)
                    points[i] *= by;
                break;
            case 2 when one:
                for (int i = 0; i < points.Length; i++)
                    points[i][axis] = Stretched(points[i][axis], c, f);
                break;
            case 3 when one:
                f = c.Factor((float)((draw + c.Span) * -0.05));
                for (int i = 0; i < points.Length; i++)
                {
                    float t = points[i][axis] - c.At, k = f * t + (1f - t);
                    for (int o = 0; o < 3; o++)
                        if (o != axis)
                            points[i][o] *= k;
                }
                break;
            case 4 when axis is >= 0 and < 6:
                Bend(points, c, c.OneSided ? (1f + draw) * 0.5f * c.Amount : draw * c.Amount);
                break;
            case 5 when c.Axis == 0:
                var centre = new Vector3(0, c.At, 0);
                for (int i = 0; i < points.Length; i++)
                {
                    var v = points[i] - centre;
                    float length = v.Length();
                    if (length > c.Span)
                        points[i] = v * (((length - c.Span) * f + c.Span) / length) + centre;
                }
                break;
            case 5 when c.Axis == 5:
                for (int i = 0; i < points.Length; i++)
                {
                    float length = MathF.Sqrt(points[i].X * points[i].X + points[i].Z * points[i].Z);
                    if (length <= c.Span)
                        continue;
                    float k = ((length - c.Span) * f + c.Span) / length;
                    points[i] *= new Vector3(k, 1f, k);
                }
                break;
            case 5 when one:
                for (int i = 0; i < points.Length; i++)
                {
                    float x = points[i][axis];
                    if (x > c.Span)
                        points[i][axis] = (x - c.Span) * f + c.Span;
                    else if (!c.OneSided && x < -c.Span)
                        points[i][axis] = (x + c.Span) * f - c.Span;
                }
                break;
        }
    }

    /// <summary>Within the span about the point — scaled, beyond it — carried along.</summary>
    private static float Stretched(float x, FactoryChange c, float f)
    {
        float carry = (f - 1f) * c.Span;
        if (x > c.At)
            return x <= c.At + c.Span ? (x - c.At) * f + c.At : x + carry;
        if (c.OneSided)
            return x;
        return c.At - c.Span <= x ? (x - c.At) * f + c.At : x - carry;
    }

    private static void Bend(Vector3[] points, FactoryChange c, float amount)
    {
        var (along, across, third) = c.Axis switch { 1 => (0, 1, 0), 2 => (1, 2, 0), 3 => (1, 0, 0), 4 => (0, 1, 2), _ => (0, 2, 1) };
        if (c.Axis < 4)
        {
            float k = MathF.Abs(c.At) <= 1.19209e-7f ? 1f : (float)(1.2 / c.At);
            for (int i = 0; i < points.Length; i++)
            {
                float side = points[i][across];
                if (MathF.Abs(side) < c.Span)
                    continue;
                float arm = c.At - points[i][along];
                var (sin, cos) = MathF.SinCos(side * amount * k);
                points[i][along] = -cos * arm + c.At;
                points[i][across] = (1f - amount) * side + arm * sin;
            }
        }
        else if (amount >= 0.01f)
        {
            float radius = 40f / amount;
            for (int i = 0; i < points.Length; i++)
            {
                float d = MathF.Sqrt(points[i][along] * points[i][along] + points[i][across] * points[i][across]);
                if (d * d < 1.19209e-7f)
                    continue;
                var (sin, cos) = MathF.SinCos(d / radius);
                float arm = points[i][third] + radius, k = arm * sin / d;
                points[i][along] *= k;
                points[i][across] *= k;
                points[i][third] = arm * cos - radius;
            }
        }
    }

    /// <summary>What a change of the piece below does to the place of the one standing on it (FUN_10020c9b0).</summary>
    private static Vector3 Moved(Vector3 at, FactoryChange c, float draw)
    {
        float f = c.Factor(draw);
        if (c.Kind == 1 && c.Axis == 0)
            return at * f;
        if (c.Kind == 1 && c.Axis < 4)
            at[c.Axis - 1] = (at[c.Axis - 1] - c.At) * f + c.At;
        else if (c.Kind == 2)
            at.Y = Stretched(at.Y, c, f);
        return at;
    }

    /// <summary>A factor along the axes of a code: 0 — all, 1…3 — one, 4…6 — two of them.</summary>
    private static Vector3 Along(int axis, float f) =>
        new(axis is 0 or 1 or 4 or 5 ? f : 1f, axis is 0 or 2 or 4 or 6 ? f : 1f, axis is 0 or 3 or 5 or 6 ? f : 1f);

    /// <summary>The pieces' pictures in the order the game paints them; cuts go over the pieces they are cut into.</summary>
    public static List<ForgedSheet> Sheets(FactoryRecipe recipe, ForgedWeapon look)
    {
        var sheets = new List<ForgedSheet>();
        for (int i = 0; i < recipe.Parts.Count; i++)
        {
            var part = recipe.Parts[i];
            if (look.Choices[i] < 1)
                continue;
            var piece = part.Variants[look.Choices[i] - 1];
            float stretch = 1f;
            for (int k = 0; k < part.Changes.Count; k++)
                if (part.Changes[k].Flags == 6)
                    stretch = part.Changes[k].Factor(-look.Draws[i][k]);
            ForgedMaterial Of(int group) => group < look.Materials.Count ? look.Materials[group] : new ForgedMaterial(0, 1 / 16f, 0);
            var layers = piece.Groups.Select((group, m) =>
            {
                var made = Of(group);
                return new ForgedLayer(m + 1, made, made.Second != 0 ? Of(made.Second) : null);
            }).ToList();
            sheets.Add(new ForgedSheet(piece.Model, part.IsCut, (part.Flags & 2) != 0, (part.Flags & 4) != 0, part.UvOffset, part.UvScale,
                1f - part.UvCut, stretch, layers));
        }
        return sheets;
    }

    /// <summary>
    /// The numbers of a weapon as it comes out of the smithy (0.9.47) [VERIFIED: code FUN_10020ed00, then the state —
    /// FUN_1001efad0]: the item's own (<paramref name="part"/> — its part 0x4000 or its source's), what the pieces add, what
    /// their changes do to weight and balance, and the quality and wear. A copy of the part with +0x30…+0x3f filled.
    /// </summary>
    public static byte[] Numbers(FactoryRecipe recipe, ForgedWeapon look, ReadOnlySpan<byte> part)
    {
        var p = part.ToArray();
        if (p.Length < PartSize)
            return p;
        const int weight = 0x30, balance = 0x31, thrust = 0x33, kind = 0x34, slash = 0x37, crush = 0x38, pierce = 0x39, secondKind = 0x3A, secondSlash = 0x3D;
        void Add(int at, int what) => p[at] = unchecked((byte)(p[at] + what));
        // as the game rounds: single precision, except where it reckons in double
        void Times(int at, float by) => p[at] = unchecked((byte)(long)MathF.Round(p[at] * by));
        void Over(int at, float by) => p[at] = unchecked((byte)(long)MathF.Round(p[at] / by));
        void TimesExact(int at, double by) => p[at] = unchecked((byte)(long)Math.Round(p[at] * by));
        static float Up(float x) => x > 0 ? 1f + x : 1f / (1f - x);
        static float Half(float x) => x * 0.5f + 0.5f;
        bool single = false;
        for (int i = 0; i < recipe.Parts.Count; i++)
        {
            var slot = recipe.Parts[i];
            if (look.Choices[i] < 1)
                continue;
            var piece = slot.Variants[look.Choices[i] - 1];
            single |= (piece.Flags & 0x800) != 0;
            int side = slot.Role == 6 ? secondSlash : slash;
            p[slot.Role == 6 ? secondKind : kind] = (byte)((piece.Flags & 0xF0) >> 4);
            Add(side, piece.Adds.Slash);
            Add(side + 1, piece.Adds.Crush);
            Add(side + 2, piece.Adds.Pierce);
            if (slot.Role != 6)
                Add(thrust, piece.Adds.Thrust);
            for (int k = 0; k < slot.Changes.Count; k++)
            {
                var c = slot.Changes[k];
                if (c.Flags == 0)
                    continue;
                float draw = look.Draws[i][k], d = draw * c.Weight;
                switch (slot.Role, c.Kind, c.Axis)
                {
                    // the blade: longer or wider, narrower to the tip, bent
                    case (1, 1, 2):
                        Times(weight, c.Factor(d));
                        Over(balance, c.Factor(d));
                        break;
                    case (1, 1, 1):
                        Times(weight, c.Factor(d));
                        Over(balance, c.Factor(d));
                        Times(slash, c.Factor(d));
                        Over(thrust, c.Factor(d));
                        break;
                    case (1, 3, 2):
                        Times(balance, Half(c.Factor(d)));
                        Over(slash, Half(c.Factor(d)));
                        Times(thrust, c.Factor(d));
                        break;
                    case (1, 4, 1) when c.OneSided:
                        Over(thrust, Up(d) * 0.25f + 0.75f);
                        break;
                    case (1, 4, 1) when (piece.Flags & 0x300) != 0:
                        Times(thrust, Half(Up((piece.Flags & 0x100) != 0 ? d : -d)));
                        break;
                    // the haft
                    case (5, 1, 2) or (5, 2, 2):
                        float haft = (float)(Up(d) * 0.4 + 0.6);
                        Times(weight, Half(haft));
                        Over(balance, haft);
                        break;
                    case (5, 1, 5):
                        TimesExact(weight, Up(d) * 0.1 + 0.9);
                        break;
                    case (4, 1, 2):
                        Times(thrust, c.Factor(d));
                        break;
                    // the head
                    case (2, 1, _):
                        float size = c.Axis > 0 ? Half(c.Factor(d)) : c.Factor(d);
                        Times(weight, Half(size));
                        Over(balance, size);
                        break;
                    case (2, 3, 2):
                        float taper = Half(Up(draw * -0.5f * c.Weight));
                        Times(weight, Half(taper));
                        Over(balance, taper);
                        break;
                    case (2, 5, 0) or (2, 5, 5):
                        double spikes = Up(draw * 0.5f * c.Weight) * 0.6 + 0.4;
                        TimesExact(pierce, spikes);
                        TimesExact(crush, 1 / spikes);
                        break;
                    case (2, 5, 2):
                        float thick = (float)(Up(draw * 0.5f * c.Weight) * 0.4 + 0.6);
                        Times(weight, Half(thick));
                        Over(balance, thick);
                        break;
                }
            }
        }
        if (single)
            p[secondKind] = 0;
        p[weight] = Math.Min(p[weight], (byte)100);
        p[balance] = Math.Min(p[balance], (byte)100);

        float q = (float)((1 - look.Wear * 0.4) * (look.Quality * 0.5 + 0.8));
        foreach (int side in new[] { slash, secondSlash })
        {
            Times(side, q);
            TimesExact(side + 1, q * 0.7 + 0.3);
            Times(side + 2, q);
        }
        Times(thrust, q);
        foreach (int at in new[] { 0x32, thrust, slash, crush, pierce, secondSlash, secondSlash + 1, secondSlash + 2 })
            p[at] = Math.Min(p[at], (byte)160);
        return p;
    }

    /// <summary>
    /// Where the patterns of the materials start (as <see cref="Apparel.Offsets"/>): four draws of the second seed in
    /// steps of 1/512 — for the material's own picture and for those of wear and dirt.
    /// </summary>
    public static (Vector2 Material, Vector2 Damage) Offsets(uint seed)
    {
        var random = new GameRandom(seed);
        float Draw() => (float)(MathF.Round(random.Next() * 512f) * 0.001953125 - 0.5);
        float x = Draw(), y = Draw(), z = Draw();
        return (new Vector2(x, y), new Vector2(z, Draw()));
    }
}
