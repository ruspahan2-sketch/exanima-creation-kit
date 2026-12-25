using System.Buffers.Binary;
using System.Numerics;
using System.Text;
using Eck.Core.Assets;
using Eck.Core.Formats.Rfc;
using Eck.Core.Formats.Rfi;
using Eck.Core.Models;

namespace Eck.Core.Levels;

/// <summary>
/// The surface of water over a hollow of the ground (0.9.70, alive since 0.9.72). The game has no water of its own — its rivers are dry beds of stones, its sewers wet mud — so the kit lays sheets: models
/// of its own, one cell of the grid large, nothing stops at them. They are furniture of the level, one for each cell where the ground lies under the water.
/// <para>What is on them — waves, foam, depth — the module paints in the game each frame (<c>src/Eck.Runtime/eck_water.c</c>, by <c>Water.glsl</c>) into pictures all sheets share; a picture covers
/// 48 × 48 m, and there are 2 × 2 sets of them, so 96 × 96 m are seen at once, each place as it is. A sheet knows its place there: 16 × 16 of them, and as many for the sea. Without the module the pictures
/// stay as they lie in the package: a dull still surface.</para>
/// </summary>
public static class GroundWater
{
    /// <summary>What the names of the sheets begin with: a pool, the sea; then where in the pictures the sheet lies.</summary>
    public const string Still = "eckwater", Sea = "ecksea";
    /// <summary>The pictures: colour and how much it hides, the relief of the waves, how smooth it is; the number of the set comes after.</summary>
    public const string Colour = "eckwtc", Waves = "eckwtn", Gloss = "eckwtg";
    /// <summary>A picture covers so many cells each way, and there are so many sets of pictures each way.</summary>
    public const int Phases = 8, Sets = 2;
    public const float Covers = Phases * RfcGridChunk.CellSize;
    /// <summary>The sheet of a sea lies so much over its calm water: the waves run up the shore.</summary>
    public const float RunsUp = 17;

    private static readonly Dictionary<string, byte[]> Made = new(StringComparer.Ordinal);
    private static byte[]? _colour, _waves, _gloss;

    /// <summary>The sheet of a cell of the level's grid.</summary>
    public static string ModelOf(RfcGridChunk grid, int column, int row, bool sea) => $"{(sea ? Sea : Still)}{Phase(column - grid.Width / 2):x}{Phase(row - grid.Height / 2):x}";

    private static int Phase(int cell) => (cell % (Phases * Sets) + Phases * Sets) % (Phases * Sets);

    /// <summary>Which set of pictures lies on a sheet, 0…3.</summary>
    public static int SetOf(string model) => IsPlaced(model) ? Digit(model[^2]) / Phases + Digit(model[^1]) / Phases * Sets : 0;

    private static bool IsPlaced(string model) => model.Length > Still.Length || model.StartsWith(Sea, StringComparison.OrdinalIgnoreCase);

    private static int Digit(char c) => Convert.ToInt32(c.ToString(), 16);

    /// <summary>Whether a name is of a sheet of water, and which kind; the first one (up to 0.9.71) had no place in its name. Null — of something else.</summary>
    public static bool? IsSea(string model) =>
        model.StartsWith(Still, StringComparison.OrdinalIgnoreCase) && model.Length is 8 or 10 ? false : model.StartsWith(Sea, StringComparison.OrdinalIgnoreCase) && (model.Length == 8 || model.StartsWith(Far, StringComparison.OrdinalIgnoreCase) && model.Length == 9) ? true : null;

    /// <summary>The model file of a sheet by its name.</summary>
    public static byte[] ModelFile(string model)
    {
        lock (Made)
            return Made.TryGetValue(model, out var file) ? file : Made[model] = RfcWriter.Write(Build(model));
    }

    /// <summary>The pictures of these sheets as they lie in the package: what is seen without the module.</summary>
    public static IEnumerable<(string Name, byte[] File, string Title)> Pictures(IEnumerable<string> models)
    {
        lock (Made)
        {
            _colour ??= RfiWriter.New(RfiWriter.NewKind.ColourAlpha, Plain(64, 24, 38, 33, 150), 64, 64);
            _waves ??= RfiWriter.New(RfiWriter.NewKind.Normal, Relief(256), 256, 256);
            _gloss ??= RfiWriter.New(RfiWriter.NewKind.Colour, Plain(64, 235, 235, 235, 255), 64, 64);
        }
        return models.Select(SetOf).Distinct().Order().SelectMany(set => new[] { (Colour + set, _colour, "Вода: цвет"), (Waves + set, _waves, "Вода: волны"), (Gloss + set, _gloss, "Вода: блеск") }).ToList();
    }

    /// <summary>The level with a sheet over each of its cells of water.</summary>
    public static byte[] Pour(byte[] level, Ground ground)
    {
        var doc = new LevelDocument(new AssetPath("Resource.rpk", "level.rfc"), level);
        if (doc.Grid is not { } grid)
            return level;
        foreach (var ((x, z), pool) in ground.Pools.OrderBy(p => p.Key.Z).ThenBy(p => p.Key.X))
        {
            var (column, row) = ground.CellOf(grid, x, z);
            var at = grid.CellCentre(column, row);
            doc.AddPlacement(ModelOf(grid, column, row, pool.Sea), Matrix4x4.CreateTranslation(at.X, SheetOf(pool), at.Y));
        }
        FarSea(doc, grid, ground);
        return doc.Write();
    }

    /// <summary>A sheet of the sea of eight by eight cells, a whole picture: for what lies beyond the level.</summary>
    private const string Far = Sea + "w";
    /// <summary>So many of them lie one behind another past the edge: 96 metres, over which nothing is drawn.</summary>
    private const int FarSheets = 2;

    /// <summary>
    /// Where a sea comes to the edge of the level it goes on to the horizon (0.9.75): whoever looks out from a shore with his own eyes sees no end of the world. Cells of the very rim get sheets like the others, past
    /// them lie great ones; there is no ground there, nobody gets so far. A level whose rim is not all sea has none.
    /// </summary>
    private static void FarSea(LevelDocument doc, RfcGridChunk grid, Ground ground)
    {
        int w = grid.Width, h = grid.Height;
        if (w % Phases != 0 || h % Phases != 0 || AtRim(grid, ground.Pools.ToDictionary(p => ground.CellOf(grid, p.Key.X, p.Key.Z), p => p.Value)) is not { } sea)
            return;
        for (int r = 0; r < h; r++)
            for (int c = 0; c < w; c++)
                if (r == 0 || c == 0 || r == h - 1 || c == w - 1)
                {
                    var at = grid.CellCentre(c, r);
                    doc.AddPlacement(ModelOf(grid, c, r, true), Matrix4x4.CreateTranslation(at.X, SheetOf(sea), at.Y));
                }
        for (int j = -FarSheets; j < h / Phases + FarSheets; j++)
            for (int i = -FarSheets; i < w / Phases + FarSheets; i++)
                if (i < 0 || j < 0 || i >= w / Phases || j >= h / Phases)
                {
                    var at = grid.CellCentre(0, 0) + new Vector2((i + 0.5f) * Covers - RfcGridChunk.CellSize / 2, (j + 0.5f) * Covers - RfcGridChunk.CellSize / 2);
                    doc.AddPlacement($"{Far}{ModelOf(grid, i * Phases, j * Phases, true)[^2..]}", Matrix4x4.CreateTranslation(at.X, SheetOf(sea), at.Y));
                }
    }

    /// <summary>The sea that lies all along the rim of a level (its last cells are never built, those next to them count); null — somewhere there is land.</summary>
    public static Pool? AtRim(RfcGridChunk grid, IReadOnlyDictionary<(int Column, int Row), Pool> pools)
    {
        int w = grid.Width, h = grid.Height;
        bool Wet(int c, int r) => pools.TryGetValue((c, r), out var pool) && pool.Sea;
        return w > 4 && h > 4 && Enumerable.Range(1, w - 2).All(c => Wet(c, 1) && Wet(c, h - 2)) && Enumerable.Range(1, h - 2).All(r => Wet(1, r) && Wet(w - 2, r)) ? pools[(1, 1)] : null;
    }

    /// <summary>How high the sheet of a pool lies.</summary>
    public static float SheetOf(Pool pool) => pool.Level + (pool.Sea ? RunsUp : 0);

    /// <summary>The names of the sheets a level has.</summary>
    public static IReadOnlySet<string> ModelsOf(RfcFile level) => level.Placements.Select(p => p.Name.Text).Where(n => IsSea(n) != null).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>The water of a level by the sheets that stand in it, cell by cell of its grid.</summary>
    public static Dictionary<(int Column, int Row), Pool> PoolsOf(RfcFile level)
    {
        var pools = new Dictionary<(int, int), Pool>();
        if (level.Grid is not { } grid)
            return pools;
        foreach (var p in level.Placements)
            if (IsSea(p.Name.Text) is { } sea)
            {
                var at = p.LocalMatrix.Translation;
                int column = (int)MathF.Floor(at.X / RfcGridChunk.CellSize) + grid.Width / 2, row = (int)MathF.Floor(at.Z / RfcGridChunk.CellSize) + grid.Height / 2;
                if (column >= 0 && row >= 0 && column < grid.Width && row < grid.Height)
                    pools[(column, row)] = new Pool(at.Y - (sea ? RunsUp : 0), sea);
            }
        return pools;
    }

    /// <summary>Whether a level file has a sheet of water in it, without reading it.</summary>
    public static bool Has(byte[] level) => level.AsSpan().IndexOf(Encoding.ASCII.GetBytes(Still)) >= 0 || level.AsSpan().IndexOf(Encoding.ASCII.GetBytes(Sea)) >= 0;

    private static RfcFile Build(string model)
    {
        bool far = model.StartsWith(Far, StringComparison.OrdinalIgnoreCase);
        float half = far ? Covers / 2 : RfcGridChunk.CellSize / 2;
        // its corner of the smallest X and Z in the picture (the picture's rows go against Z, as everywhere; all of it lies from 0 to 1: the pictures do not go on beyond their edges)
        bool placed = IsPlaced(model);
        float u = placed ? Digit(model[^2]) % Phases : 0, v = placed ? Digit(model[^1]) % Phases : 0;
        var source = new SourceModel();
        // (the game knows a surface by its name: one for each set of pictures)
        string surface = Still + SetOf(model);
        source.Materials.Add(new SourceMaterial { Name = surface });
        source.Positions.AddRange([new(-half, 0, -half), new(half, 0, -half), new(half, 0, half), new(-half, 0, half)]);
        source.Uvs.AddRange(source.Positions.Select(p => far ? new Vector2((p.X + half) / Covers, 1 - (p.Z + half) / Covers)
            : new Vector2((u + p.X / RfcGridChunk.CellSize + 0.5f) / Phases, 1 - (v + p.Z / RfcGridChunk.CellSize + 0.5f) / Phases)));
        SourceCorner C(int i) => new(i, i, -1);
        source.Triangles.Add(new SourceTriangle(C(0), C(3), C(2), 0));
        source.Triangles.Add(new SourceTriangle(C(0), C(2), C(1), 0));
        return GameModel.Build(source, model, [(surface, Material(SetOf(model)))], new GameModelOptions(Solid: false));
    }

    /// <summary>
    /// The game's standard surface with the three pictures: laid over what lies under it by how much it hides, its light on top whole (one, one − source alpha), so that the thinnest water still glitters.
    /// </summary>
    public static RfcMaterial Material(int set = 0)
    {
        var made = GameMaterials.Make(Still + set, new Vector3(1), new GameMaterials.Pictures(Colour + set, Waves + set, Gloss: Gloss + set), 1, "stn");
        var r = made.Record;
        // not quite 1: what hides all is drawn among the walls (FUN_10006cc60)
        BinaryPrimitives.WriteSingleLittleEndian(r.AsSpan(0x38), 0.985f);
        BinaryPrimitives.WriteUInt32LittleEndian(r.AsSpan(0x44), 0x103);
        // it takes no light from what lies under it
        BinaryPrimitives.WriteUInt32LittleEndian(r.AsSpan(0x4C), BinaryPrimitives.ReadUInt32LittleEndian(r.AsSpan(0x4C)) | 4);
        // a shader the game has for no other surface like it, and what the module knows it by there (eck_deep.c): an opacity that falls with the angle, by two hundredths (the game takes no less than one for
        // such a one), five times as steep as usual
        BinaryPrimitives.WriteUInt32LittleEndian(r.AsSpan(0x48), BinaryPrimitives.ReadUInt32LittleEndian(r.AsSpan(0x48)) | 0x800);
        BinaryPrimitives.WriteSingleLittleEndian(r.AsSpan(0x64), 0.02f);
        BinaryPrimitives.WriteSingleLittleEndian(r.AsSpan(0x68), 5);
        // what it mirrors when seen from above: less than two hundredths, as water does (0.135 of the picture's scale); more is a white spot under the sun
        foreach (int at in new[] { 0x20, 0x24, 0x28 })
            BinaryPrimitives.WriteSingleLittleEndian(r.AsSpan(at), 0.135f);
        return new RfcMaterial(made.Name, r);
    }

    private static byte[] Plain(int size, byte r, byte g, byte b, byte a)
    {
        var rgba = new byte[size * size * 4];
        for (int i = 0; i < rgba.Length; i += 4)
            (rgba[i], rgba[i + 1], rgba[i + 2], rgba[i + 3]) = (r, g, b, a);
        return rgba;
    }

    /// <summary>A picture of small waves that meets itself at the edges: normals, green upwards as in the game's own.</summary>
    public static byte[] Relief(int size)
    {
        // (whole numbers of waves across the picture; their strength falls with their number)
        (int X, int Y, float Strength, float Phase)[] waves =
        [
            (4, 8, 1, 0.3f), (-8, 4, 0.9f, 1.7f), (12, 8, 0.6f, 4.1f), (8, -12, 0.6f, 2.2f), (-16, 12, 0.4f, 5.3f), (20, 4, 0.35f, 0.9f), (4, 24, 0.3f, 3.6f), (-24, -16, 0.22f, 2.8f), (28, -12, 0.2f, 1.1f),
        ];
        var rgba = new byte[size * size * 4];
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float u = (x + 0.5f) / size * MathF.Tau, v = (y + 0.5f) / size * MathF.Tau, dx = 0, dy = 0;
                foreach (var (wx, wy, strength, phase) in waves)
                {
                    float slope = strength * MathF.Cos(u * wx + v * wy + phase), length = MathF.Sqrt(wx * wx + wy * wy);
                    dx += slope * wx / length;
                    dy += slope * wy / length;
                }
                var n = Vector3.Normalize(new Vector3(-dx * 0.05f, dy * 0.05f, 1));
                int i = (y * size + x) * 4;
                rgba[i] = (byte)MathF.Round((n.X * 0.5f + 0.5f) * 255);
                rgba[i + 1] = (byte)MathF.Round((n.Y * 0.5f + 0.5f) * 255);
                rgba[i + 2] = (byte)MathF.Round((n.Z * 0.5f + 0.5f) * 255);
                rgba[i + 3] = 255;
            }
        return rgba;
    }
}
