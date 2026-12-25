using System.Buffers.Binary;
using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Diagnostics;
using Eck.Core.Formats.Rfc;
using Eck.Core.Formats.Rpk;

namespace Eck.Core.Levels;

/// <summary>
/// The heights of a level, three whole numbers (centimetres) of its environment block 0xEC00DC00 (0.9.48).
/// <para>
/// [VERIFIED: code FUN_1001C7C60, FUN_10007D840; in the game 22.12.2026, research/evidence/walk_height_report.md]
/// <see cref="WalkTop"/> (+0x90) is where the columns of the walk map end (<see cref="WalkMap"/>): nobody, the player
/// neither, goes to a place higher than 150 cm under it — 190 cm in the story's levels, 950 in the open arenas; 0 — the
/// game takes <see cref="Top"/>. <see cref="Top"/> (+0x98) is the upper face of the light volume (FUN_1001F2920: 64 cells
/// of 20 cm down from it) and, with <see cref="Bottom"/> (+0x94), the bounds of the sun's shadow (FUN_10008E2B0).
/// </para>
/// </summary>
public readonly record struct LevelHeights(int WalkTop, int Bottom, int Top)
{
    private const int WalkAt = 0x90, BottomAt = 0x94, TopAt = 0x98;

    /// <summary>How much of the column is closed at its top.</summary>
    public const int Closed = (WalkMap.Steps - WalkMap.MostTop) * WalkMap.Step;

    /// <summary>What a level without the block has (FUN_100059850).</summary>
    public static readonly LevelHeights Default = new(340, 0, 340);

    /// <summary>The highest place people walk in the level, centimetres (a floor is entered half a step under itself).</summary>
    public int Walkable => (WalkTop != 0 ? WalkTop : Top) - Closed;

    public static LevelHeights Read(RfcFile level)
    {
        if (Block(level) is not { } b)
            return Default;
        var d = b.Chunk.Data;
        int At(int o) => BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(o));
        return new LevelHeights(At(WalkAt), At(BottomAt), At(TopAt));
    }

    /// <summary>Puts the numbers into the level's block; false — the level has none.</summary>
    public bool Write(RfcFile level)
    {
        if (Block(level) is not { } b)
            return false;
        // the bytes may be shared with another reading of the file
        var d = (byte[])b.Chunk.Data.Clone();
        BinaryPrimitives.WriteInt32LittleEndian(d.AsSpan(WalkAt), WalkTop);
        BinaryPrimitives.WriteInt32LittleEndian(d.AsSpan(BottomAt), Bottom);
        BinaryPrimitives.WriteInt32LittleEndian(d.AsSpan(TopAt), Top);
        b.Chunk.Data = d;
        return true;
    }

    private static RfcRawTopChunk? Block(RfcFile level) =>
        level.Chunks.OfType<RfcRawTopChunk>().FirstOrDefault(c => c.Type == RfcChunkTypes.Environment && c.Chunk.Data.Length >= TopAt + 4);

    // ---------------------------------------------------------------- a level with floors of its own

    /// <summary>Over a floor: room for the light of its torches and for a head.</summary>
    private const int LightOver = 300;
    /// <summary>
    /// The volume the game reckons light from above in: 64 layers of 20 cm that hang from <see cref="Top"/> down (FUN_1001f2360, FUN_1001f2920; its 128 layers for higher levels are not reached: the volume is
    /// made before the heights of the level are read). What lies lower than that has no light but the sun's: its shades are black [VERIFIED: in the game, 24.12.2026 — with the top at 1460 the ground at 0 lay
    /// under the volume].
    /// </summary>
    public const int LightDeep = 64 * 20;
    /// <summary>Over a floor for the walk map: the closed end of the column and a step.</summary>
    private const int WalkOver = Closed + 2 * WalkMap.Step;

    /// <summary>
    /// The heights a level needs for what was put into it: people can come on foot, step by step, to a place higher than the
    /// level lets them — a floor of one's own at the top of one's own stairs — and the level is made higher, no more than
    /// that: what is over the end of the columns does not get into the walk map. Null — the level is right as it is.
    /// </summary>
    /// <param name="original">The game's level this one is made of; null — everything in it is new.</param>
    /// <param name="own">A model that is not in the game's library; null — there is none.</param>
    /// <param name="terrain">The ground of the level.</param>
    /// <param name="laid">That ground is the project's (0.9.70); <paramref name="before"/> — what the game has there, null — none.</param>
    public static LevelHeights? Needed(GameData game, RfcFile level, RfcFile? original, Func<string, RfcFile?>? own = null, LevelTerrain? terrain = null, bool laid = false, LevelTerrain? before = null)
    {
        var now = Read(level);
        int limit = now.Walkable;
        // what the game itself has put there is right with the game's own heights
        var kept = new Dictionary<PlacementKey, int>();
        foreach (var p in original?.Placements ?? [])
            kept[new PlacementKey(p)] = kept.GetValueOrDefault(new PlacementKey(p)) + 1;
        var added = new HashSet<RfcPlacement>(ReferenceEqualityComparer.Instance);
        foreach (var p in level.Placements)
        {
            var key = new PlacementKey(p);
            if (kept.TryGetValue(key, out int n) && n > 0)
                kept[key] = n - 1;
            else
                added.Add(p);
        }
        // a hill of the project's own: ground that lies higher than the game's in the same place
        bool Raised(Vector3 q) => laid && q.Y > limit - WalkMap.Step && !(before?.HeightAt(q.X, q.Z) is { } was && MathF.Abs(was - q.Y) < 5);
        bool hill = laid && terrain != null && terrain.Tiles.Any(t => terrain.Heights(t).Max() > limit);
        if (!hill && !added.Any(p => HighestOf(game, p, own) > limit))
            return null;

        var things = WalkMap.Collect(game, level, own, terrain);
        int width = level.Grid?.Width ?? 0, height = level.Grid?.Height ?? 0;
        var first = WalkMap.Build(things, width, height, limit + Closed);
        // from every place people can stand at now
        var start = new List<Vector3>();
        for (int z = 1; z < first.Height - 1; z++)
            for (int x = 1; x < first.Width - 1; x++)
                for (int layer = 0; layer < 2; layer++)
                    if (first.Top(x, z, layer) is not 0 and not WalkMap.Closed and var top)
                    {
                        var c = first.Centre(x, z);
                        start.Add(new Vector3(c.X, first.HeightOf(top), c.Y));
                    }
        var made = new HashSet<(int, int)>();
        foreach (var t in things)
            if (t.Source is RfcPlacement p && added.Contains(p))
                foreach (var q in t.Points)
                    if (q.Y > limit - WalkMap.Step)
                        made.Add(first.ColumnOf(q.X, q.Z));
        if (hill)
            foreach (var q in things.Where(t => t.Source == null).SelectMany(t => t.Points).Where(Raised))
                made.Add(first.ColumnOf(q.X, q.Z));
        // up the stairs a flight at a time
        int walk = limit + Closed, reached = limit;
        for (int turn = 0; turn < 64; turn++)
        {
            var map = WalkMap.Build(things, width, height, walk + 6 * WalkMap.Step);
            var seen = map.Reach(start.Select(s => map.Under(s)).OfType<(int, int, int)>());
            int highest = reached;
            foreach (var (x, z) in made)
            {
                if (x <= 0 || z <= 0 || x >= map.Width - 1 || z >= map.Height - 1)
                    continue;
                for (int layer = 0; layer < 2; layer++)
                    if (seen[(z * map.Width + x) * 2 + layer])
                        highest = Math.Max(highest, (int)map.HeightOf(map.Top(x, z, layer)));
            }
            if (highest <= reached)
                break;
            reached = highest;
            walk = reached + WalkOver;
        }
        if (reached <= limit)
            return null;
        // a high place is worth less than the light of the whole level under it
        return new LevelHeights(walk, now.Bottom, Math.Max(now.Top, Math.Min(reached + LightOver, now.Bottom + LightDeep)));
    }

    /// <summary>
    /// The same with the light's volume hung so low that it holds the bottom of a ground somebody has dug (0.9.75): over a sea deeper than the volume reaches there is no light from above at all, the water far out
    /// was brown. What stands higher than its top gets less of that light — the crowns of trees — and the volume never goes down into the hills people walk on.
    /// </summary>
    public LevelHeights Lit(LevelTerrain terrain)
    {
        float lowest = float.MaxValue, highest = float.MinValue;
        foreach (var tile in terrain.Tiles)
            foreach (float y in terrain.Heights(tile))
                (lowest, highest) = (MathF.Min(lowest, y), MathF.Max(highest, y));
        int bottom = (int)MathF.Floor(lowest) - 2 * WalkMap.Step;
        if (terrain.Tiles.Count == 0 || Top - LightDeep <= bottom)
            return this;
        int top = Math.Min(Top, Math.Max(bottom + LightDeep, (int)MathF.Ceiling(highest) + LightOver));
        // (the walk map keeps its height: nought means «as the light»)
        return new LevelHeights(WalkTop != 0 ? WalkTop : Top, Math.Min(Bottom, bottom), top);
    }

    private static float HighestOf(GameData game, RfcPlacement p, Func<string, RfcFile?>? own)
    {
        RfcFile? file = null;
        var path = new AssetPath("Objlib.rpk", p.Name.Text);
        try
        {
            file = game.FindEntry(path) != null ? game.ReadModel(path) : own?.Invoke(p.Name.Text);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or IO.EckFormatException)
        {
            Log.Warn("level", $"Высота уровня: модель {p.Name.Text} не читается: {ex.Message}");
        }
        var at = p.LocalMatrix;
        float top = float.MinValue;
        foreach (var q in WalkMap.PointsOf(file))
            top = MathF.Max(top, Vector3.Transform(q, at).Y);
        return top;
    }

    /// <summary>A furniture record as it stands in the file: name and matrix.</summary>
    private readonly record struct PlacementKey(string Name, float X, float Y, float Z, int Rest)
    {
        public PlacementKey(RfcPlacement p) : this(p.Name.Text.ToLowerInvariant(), p.Matrix[9], p.Matrix[10], p.Matrix[11], Hash(p.Matrix))
        {
        }

        private static int Hash(float[] m)
        {
            var h = new HashCode();
            for (int i = 0; i < 9; i++)
                h.Add(m[i]);
            return h.ToHashCode();
        }
    }

    /// <summary>
    /// The levels of a build made as high as what was put into them needs; the own models are taken from the same build.
    /// Says what was changed: «Уровень exanima01: ходить можно до 320 см (было 190)».
    /// </summary>
    public static List<string> Fit(GameData game, List<BuiltLevel> built)
    {
        var said = new List<string>();
        var own = new Dictionary<string, RfcFile?>(StringComparer.OrdinalIgnoreCase);
        RfcFile? Own(string name)
        {
            if (!own.TryGetValue(name, out var file))
                own[name] = file = built.FirstOrDefault(b => b.Target.Package.Equals(GameData.OwnModels, StringComparison.OrdinalIgnoreCase) &&
                    b.Target.Entry.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } b ? RfcReader.Parse(b.Data) : null;
            return file;
        }
        for (int i = 0; i < built.Count; i++)
        {
            var b = built[i];
            if (!b.IsLevel)
                continue;
            var level = RfcReader.Parse(b.Data);
            if (!LevelScene.IsLevel(level))
                continue;
            var from = b.From ?? b.Target;
            var (original, terrain) = WalkArea.Origin(game, from, level.Grid);
            // a level of the kit's own in the place of the game's one has no ground, unless one is laid under it (0.9.70)
            var ground = b.Target with { Entry = Path.ChangeExtension(b.Target.Entry, ".rft") };
            var before = terrain;
            var laid = built.Find(o => o.Target.Equals(ground));
            if (laid != null)
                terrain = LevelTerrain.Read(game, ground, laid.Data, level.Grid);
            else if (b.RemoveEntries.Any(e => e.EndsWith(".rft", StringComparison.OrdinalIgnoreCase)))
                terrain = null;
            var was = Read(level);
            var higher = Needed(game, level, original, Own, terrain, laid != null, before);
            var heights = higher ?? was;
            if (laid != null && terrain != null)
                heights = heights.Lit(terrain);
            if (heights == was || !heights.Write(level))
                continue;
            built[i] = b with { Data = RfcWriter.Write(level) };
            if (higher == null)
            {
                Log.Info("level", $"{b.Target}: земля ниже света уровня, высота света {was.Top} → {heights.Top}");
                continue;
            }
            string text = $"{(StartRoomLevel.IsProjectSource(from) ? "Стартовая комната" : $"Уровень {Path.GetFileNameWithoutExtension(from.Entry)}")}: ходить можно до {heights.Walkable} см (было {was.Walkable})";
            said.Add(text);
            Log.Info("level", $"{text}; высота света {was.Top} → {heights.Top}");
        }
        return said;
    }
}
