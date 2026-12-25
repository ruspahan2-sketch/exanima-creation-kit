using System.Numerics;
using Eck.Core.Formats.Rfc;
using Eck.Core.Models;

namespace Eck.Core.Levels;

/// <summary>
/// A fire the game lights at a node of a model (<c>FUN_1000f2a70</c>, r4 §7.3): the light by the fire's size — the template of that size, its strength
/// and reach times the root of the size.
/// </summary>
/// <param name="At">The node, in the model's space.</param>
/// <param name="Node">Its number among the nodes of the file (from 0).</param>
public sealed record ModelFire(Vector3 At, float Size, int Node)
{
    private (Vector3 Srgb, float Intensity, float Range, float Lift, float Scale) Template => Size switch
    {
        <= 0.35f => (new(1f, 0.68f, 0.43f), 8, (double)Size > 0.2 ? 1500 * 1.25f : 1500, 5, Size),
        < 0.5f => (new(1f, 0.70f, 0.46f), 8, 1500, 40, Size),
        <= 1f => (new(1f, 0.70f, 0.45f), 12, 1600, 50, Size),
        _ => (new(1f, 0.68f, 0.43f), 12, 1500, 40, Size * 0.5f),
    };

    /// <summary>Linear, as the light of a level's node (<see cref="LevelLight.Color"/>).</summary>
    public Vector3 Color => Srgb.ToLinear(Template.Srgb);
    public float Intensity => Template.Intensity * MathF.Sqrt(Template.Scale);
    public float Range => Template.Range * MathF.Sqrt(Template.Scale);
    /// <summary>How far above the node its light is.</summary>
    public float Lift => Template.Lift;
}

/// <summary>
/// What a model of the game shines with by itself, wherever it stands (0.9.57): lamps have a light node inside (20 models, about 900 of them in the
/// game's levels), braziers and torches — a node «_Fire…» with the size of the fire (23 models). The editor showed only torches lit.
/// </summary>
/// <param name="Lamps">The light nodes, in the model's space, each with its node's number and the number of the node it hangs on (−1 — none).</param>
/// <param name="Fires">The fires that burn by themselves.</param>
/// <param name="FireAt">Where an item that burns by its own record (class 8 of the mechanisms) has its fire: the node «_FirePos»; null — the model has none, the record says how high.</param>
public sealed record ModelGlow(IReadOnlyList<(LevelLight Light, int Node, int On)> Lamps, IReadOnlyList<ModelFire> Fires, (Vector3 At, int Node)? FireAt)
{
    /// <summary>The size of a fire: one float in a sub-chunk of its node.</summary>
    public const uint FireChunk = 0x3DD0E002;

    public static readonly ModelGlow None = new([], [], null);

    public bool Any => Lamps.Count > 0 || Fires.Count > 0;

    /// <param name="nodes">The nodes of the file where the model is shown (<see cref="ModelNode.Of"/>).</param>
    public static ModelGlow Of(RfcFile model, IReadOnlyList<ModelNode> nodes)
    {
        var all = model.Nodes.ToList();
        if (all.Count == 0 || nodes.Count != all.Count)
            return None;
        var lamps = new List<(LevelLight, int, int)>();
        var fires = new List<ModelFire>();
        (Vector3, int)? own = null;
        for (int i = 0; i < all.Count; i++)
        {
            if (all[i].ChunkType == RfcChunkTypes.NodeLight && LevelLight.TryRead(all[i], all) is { } light)
                lamps.Add((light with { Position = nodes[i].Place.Translation }, i, nodes[i].Parent));
            else if (all[i].SubChunks.FirstOrDefault(c => c.Type == FireChunk) is { Data.Length: >= 4 } fire && BitConverter.ToSingle(fire.Data, 0) is > 0 and < 10 and var size)
                fires.Add(new ModelFire(nodes[i].Place.Translation, size, i));
            else if (all[i].Name.Text.StartsWith("_FirePos", StringComparison.OrdinalIgnoreCase))
                own = (nodes[i].Place.Translation, i);
        }
        return new ModelGlow(lamps, fires, own);
    }

    /// <summary>
    /// The fire of an item that burns always (<c>FUN_100149740</c>): class 8 of the mechanisms, its size in hundredths at +8, from 0.25 to 10, and how
    /// high it is above the model's zero, in hundredths of a centimetre at +10 (for a model without the node «_FirePos»); null — the record is of
    /// something else. Class 6 — the same fire, but it waits for a signal.
    /// </summary>
    public static (float Size, float Up)? OperativeFire(byte[]? operative) =>
        operative is { Length: >= 12 } && operative[0] == 8
            ? (Math.Clamp((float)(BitConverter.ToUInt16(operative, 8) * 0.01), 0.25f, 10f), BitConverter.ToUInt16(operative, 10) * 0.01f) : null;

    /// <summary>All the fires of a model that stands as an item with that fire of its record (null — none of its own).</summary>
    public IEnumerable<ModelFire> Burning((float Size, float Up)? own) =>
        own is not { } o ? Fires : Fires.Append(FireAt is { } at ? new ModelFire(at.At, o.Size, at.Node) : new ModelFire(new Vector3(0, o.Up, 0), o.Size, 0));
}
