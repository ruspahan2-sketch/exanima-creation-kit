using System.Runtime.CompilerServices;
using Eck.Core.Characters;
using Eck.Core.Formats.Rdb;
using Eck.Core.Formats.Rfc;
using Eck.Core.Items;
using Eck.Core.Levels;
using Eck.Core.Physics;

namespace Eck.Core.Assets;

/// <summary>
/// What a thing sounds like when it strikes against something (0.9.58, 0.9.61): a thing falls with the sounds of its physical material — the code in the surface
/// material names the set in Sound.rpk (<c>wod</c> → <c>wodcol01…06</c>, heard in the game, physics_report.md §7).
/// </summary>
public static class StrikeSounds
{
    private const string Package = "Sound.rpk";
    private static readonly ConditionalWeakTable<GameData, Dictionary<string, List<string>>> Sets = new();

    /// <summary>The game's sound sets: the name without its number → the entries.</summary>
    public static IReadOnlyDictionary<string, List<string>> SetsOf(GameData game) => Sets.GetValue(game, g =>
        g.Package(Package).Entries.Select(e => e.Name).GroupBy(n => n.TrimEnd("0123456789".ToCharArray()), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(s => s.Key, s => s.Order(StringComparer.OrdinalIgnoreCase).ToList(), StringComparer.OrdinalIgnoreCase));

    /// <summary>One sound of the first set the game has; another one each time.</summary>
    public static AssetPath? Pick(GameData game, IEnumerable<string> sets, int turn)
    {
        foreach (var s in sets)
            if (SetsOf(game).TryGetValue(s, out var list) && list.Count > 0)
                return new AssetPath(Package, list[(int)((uint)turn % (uint)list.Count)]);
        return null;
    }

    /// <summary>
    /// What a thing sounds like when it strikes against something: the set of what most of it is made of (the game: body +0x470) — of a torch its wood, not its
    /// fire, of a helmet its iron, not the rustle.
    /// </summary>
    public static IReadOnlyList<string> Strike(GameData game, LevelObjects.Globals globals, RdbDatabase? level, object record, RfcFile? model = null)
    {
        bool Has(uint kind) => record is RfcObjectInstance i && LoadedPart.Of(i.Ref, kind, level, globals.Database) != null;
        bool weapon = Has(RdbPart.Weapon);
        if (Material(game, model, weapon) is { } own)
            return [own, "wdlcol"];
        // (a weapon put together of parts has no model of its own: it is iron)
        if (record is RfcObjectInstance t && LoadedPart.Of(t.Ref, RdbPart.Apparel, level, globals.Database) is { } part && Apparel.Read(part) is { } a)
            return a.Layers.Any(l => l.Material == 11) ? ["mtccol"] : a.Layers.Any(l => l.Material is >= 12 and <= 16) ? ["mthcol"] : ["cltcol"];
        return record is RfcPlacement ? ["stncol"] : weapon ? ["mtlcol"] : Has(RdbPart.Shield) || Has(RdbPart.Container) ? ["wodcol"] : ["wdlcol"];
    }

    /// <summary>The set of the physical material most of the model is made of; null — its surfaces name none.</summary>
    /// <param name="weapon">Its iron is what strikes the floor, however long the haft.</param>
    private static string? Material(GameData game, RfcFile? model, bool weapon = false)
    {
        if (model == null)
            return null;
        var share = new Dictionary<string, int>();
        foreach (var g in model.Nodes.Where(n => n.Mesh != null).SelectMany(n => n.Mesh!.Groups))
        {
            var code = game.FindMaterial(g.Material.Text, model).Material is { } m ? PhysicsMaterials.Normalize(PhysicsMaterials.CodeOf(m)) : "";
            // (the iron of tools has no code of its own, only its name says it: mtliron03)
            if (code.Length == 0 && g.Material.Text.StartsWith("mtl", StringComparison.OrdinalIgnoreCase))
                code = "mtl";
            if (code.Length > 0)
                share[code] = share.GetValueOrDefault(code) + g.LastTriangle - g.FirstTriangle + 1;
        }
        // (metal of all kinds: mtl, mtlm, mth, mtc, mtv)
        if (weapon && share.Where(s => s.Key.StartsWith("mt", StringComparison.Ordinal)).OrderByDescending(s => s.Value).Select(s => s.Key).FirstOrDefault() is { } iron)
            return PhysicsMaterials.SoundStem(iron);
        return share.Count == 0 ? null : PhysicsMaterials.SoundStem(share.MaxBy(s => s.Value).Key);
    }
}
