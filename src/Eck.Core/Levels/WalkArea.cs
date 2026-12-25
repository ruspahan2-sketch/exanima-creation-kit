using System.Numerics;
using Eck.Core.Assets;
using Eck.Core.Formats.Rfc;

namespace Eck.Core.Levels;

/// <summary>
/// Where people will walk in a level as it goes into the game (0.9.48): its walk map with the heights the kit gives it
/// (<see cref="LevelHeights.Fit"/>), and what of it is reached on foot from some places.
/// </summary>
/// <param name="Reached">By column and layer: index (z · width + x) · 2 + layer.</param>
/// <param name="Was">The heights the level's file has; <paramref name="Heights"/> — those it goes into the game with.</param>
public sealed record WalkArea(WalkMap Map, bool[] Reached, LevelHeights Was, LevelHeights Heights)
{
    /// <summary>Square metres one can stand on, and of them reached.</summary>
    public (float All, float Reached) Metres()
    {
        int all = 0, reached = 0;
        for (int i = 0; i < Reached.Length; i++)
            if (Map.Top(i / 2 % Map.Width, i / 2 / Map.Width, i & 1) is not 0 and not WalkMap.Closed)
            {
                all++;
                if (Reached[i])
                    reached++;
            }
        const float cell = WalkMap.Cell * WalkMap.Cell / 10_000f;
        return (all * cell, reached * cell);
    }

    /// <param name="source">The level's place in the game (the start room — <see cref="StartRoomLevel.ProjectSource"/>): its ground, what in it is new.</param>
    /// <param name="own">A model that is not in the game's library; null — there is none.</param>
    /// <param name="from">Places somebody stands at (his feet); one with nothing under it is taken a step or two aside.</param>
    /// <param name="ground">The ground of the level when it is not the game's: the whole file (<see cref="Ground.Write"/>).</param>
    public static WalkArea Of(GameData game, RfcFile level, AssetPath source, Func<string, RfcFile?>? own, IEnumerable<Vector3> from, byte[]? ground = null)
    {
        var (original, before) = Origin(game, source, level.Grid);
        var terrain = ground != null ? LevelTerrain.Read(game, StoryStart.Level, ground, level.Grid) : before;
        var was = LevelHeights.Read(level);
        var heights = LevelHeights.Needed(game, level, original, own, terrain, ground != null, before) ?? was;
        var map = WalkMap.Build(WalkMap.Collect(game, level, own, terrain), level.Grid?.Width ?? 0, level.Grid?.Height ?? 0, heights.Walkable + LevelHeights.Closed);
        return new WalkArea(map, map.Reach(from.Select(p => Under(map, p)).OfType<(int, int, int)>()), was, heights);
    }

    /// <summary>The game's level a level is made of, and its ground; nulls — the kit's own (the start room, a file from elsewhere).</summary>
    internal static (RfcFile? Level, LevelTerrain? Terrain) Origin(GameData game, AssetPath source, RfcGridChunk? grid) =>
        StartRoomLevel.IsProjectSource(source) || game.FindEntry(source) == null ? (null, null) : (game.ReadModel(source), LevelTerrain.Load(game, source, grid));

    private static (int, int, int)? Under(WalkMap map, Vector3 feet)
    {
        for (int ring = 0; ring <= 2; ring++)
            for (int dz = -ring; dz <= ring; dz++)
                for (int dx = -ring; dx <= ring; dx++)
                    if (Math.Max(Math.Abs(dx), Math.Abs(dz)) == ring && map.Under(feet + new Vector3(dx, 0, dz) * WalkMap.Cell) is { } at)
                        return at;
        return null;
    }
}
