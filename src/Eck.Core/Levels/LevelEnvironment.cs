using System.Numerics;
using Eck.Core.Formats.Rfc;
using Eck.Core.Models;

namespace Eck.Core.Levels;

/// <summary>
/// A level's light environment, chunk 0xEC00DC00 (0xF8 bytes; reader FUN_1001c7c60, applied by FUN_10007d840;
/// work/research/r4/REPORT.md §6.4, VERIFIED there): +0x30 vec4 base light of the voxel light volume, +0x40 the
/// ambient colour (sRGB). The game lights indirectly with linear(ambient) × 15 times its light volume.
/// </summary>
public sealed record LevelEnvironment(Vector3 AmbientSrgb, Vector4 BaseLight)
{
    /// <summary>exanima01–05 and most arenas: ambient 0.627 grey, base light 0.0395.</summary>
    public static readonly LevelEnvironment Default = new(new Vector3(0.627f), new Vector4(0.0395462f));

    /// <summary>The game's "Ambient.xyz": linear(ambient colour) × 15 (r4 §6.1).</summary>
    public Vector3 IndirectColor => Srgb.ToLinear(AmbientSrgb) * 15f;

    public static LevelEnvironment? Read(RfcFile file)
    {
        var chunk = file.Chunks.OfType<RfcRawTopChunk>().FirstOrDefault(c => c.Type == RfcChunkTypes.Environment);
        var d = chunk?.Chunk.Data;
        if (d == null || d.Length < 0x4C)
            return null;
        float F(int o) => BitConverter.ToSingle(d, o);
        var ambient = new Vector3(F(0x40), F(0x44), F(0x48));
        var base4 = new Vector4(F(0x30), F(0x34), F(0x38), F(0x3C));
        if (!float.IsFinite(ambient.X + ambient.Y + ambient.Z) || !float.IsFinite(base4.X))
            return null;
        return new LevelEnvironment(ambient, base4);
    }
}
