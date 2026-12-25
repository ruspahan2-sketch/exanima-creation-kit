using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;

namespace Eck.Core.Formats.Rft;

/// <summary>
/// A level's height-field terrain, "Resource.rpk/&lt;level&gt;.rft" (magic 0x3EEFAD01). Read only: the game never
/// writes it. Layout from the exe (FUN_1001b63e0, FUN_1001b62d0; work/research/r5/REPORT.md §3), checked on all 17
/// files of the game.
/// <para>Header (40 bytes): u32 magic, u32 0, char[16] palette name ("UWA1" → "uwa1.ftb"), f32 20.0 (meaning
/// unknown), i32 blocks across, i32 blocks down, u32 block count; then chunks {u32 tag, u32 size, data}. Chunk
/// 0xBDAD is one block of 4800 × 4800 units.</para>
/// </summary>
public sealed class RftFile
{
    public const uint Magic = 0x3EEFAD01;
    public const uint BlockTag = 0xBDAD;
    public const uint LayerTag = 0xBD01;
    /// <summary>Quads along a block's side.</summary>
    public const int Quads = 240;
    /// <summary>Vertices along a block's side.</summary>
    public const int Vertices = Quads + 1;
    /// <summary>Stored height samples along a side: the vertices plus a border (one before, two after).</summary>
    public const int Samples = 244;
    /// <summary>Distance between vertices, units.</summary>
    public const float Spacing = 20f;
    /// <summary>Side of a block, units (8 level cells of 600).</summary>
    public const float BlockSize = Quads * Spacing;
    /// <summary>World Y = stored height × 2 (TStaticTerrain+0xc0 = 1.0 × 20 × 0.1; CONFIRMED in code, VERIFIED on object heights).</summary>
    public const float HeightScale = 2f;
    /// <summary>Bytes per row of the hole mask.</summary>
    public const int HoleRow = 31;

    public required string Palette { get; set; }
    public float Unknown20 { get; init; }
    /// <summary>Blocks across (X) and down (Z).</summary>
    public required int Width { get; init; }
    public required int Height { get; init; }
    public required List<RftBlock> Blocks { get; init; }

    public RftBlock? Block(int bx, int by) => Blocks.FirstOrDefault(b => b.X == bx && b.Y == by);

    /// <summary>Centre of block (bx, by) in level space: the terrain is centred on the origin like the level grid.</summary>
    public (float X, float Z) BlockCentre(int bx, int by) =>
        ((bx - (Width - 1) * 0.5f) * BlockSize, (by - (Height - 1) * 0.5f) * BlockSize);

    public static RftFile Read(byte[] data)
    {
        if (data.Length < 40 || BinaryPrimitives.ReadUInt32LittleEndian(data) != Magic)
            throw new InvalidDataException("Не файл земли .rft (нет метки 0x3EEFAD01)");
        var span = data.AsSpan();
        string palette = Name(span.Slice(8, 16));
        float f20 = BinaryPrimitives.ReadSingleLittleEndian(span[24..]);
        int w = BinaryPrimitives.ReadInt32LittleEndian(span[28..]);
        int h = BinaryPrimitives.ReadInt32LittleEndian(span[32..]);
        var blocks = new List<RftBlock>();
        int p = 40;
        // FUN_1001b63e0 reads while pos + 8 < size
        while (p + 8 < data.Length)
        {
            uint tag = BinaryPrimitives.ReadUInt32LittleEndian(span[p..]);
            int size = BinaryPrimitives.ReadInt32LittleEndian(span[(p + 4)..]);
            if (size < 0 || p + 8 + size > data.Length)
                throw new InvalidDataException($"Обрезанный блок земли по смещению 0x{p:X}");
            if (tag == BlockTag)
                blocks.Add(RftBlock.Read(span.Slice(p + 8, size), p));
            p += 8 + size;
        }
        return new RftFile { Palette = palette, Unknown20 = f20, Width = w, Height = h, Blocks = blocks };
    }

    /// <summary>The file again: the 17 files of the game come out byte for byte (0.9.70).</summary>
    public byte[] Write()
    {
        using var to = new MemoryStream(40 + Blocks.Count * 300_000);
        using var w = new BinaryWriter(to);
        w.Write(Magic);
        w.Write(0u);
        w.Write(NameBytes(Palette));
        w.Write(Unknown20);
        w.Write(Width);
        w.Write(Height);
        w.Write(Blocks.Count);
        foreach (var b in Blocks)
        {
            bool holes = b.Holes != null && ((b.Flags & RftBlock.HasHoles) != 0 || Array.Exists(b.Holes, v => v != 0));
            int layers = 4 + b.Layers.Count * (16 + Vertices * Vertices);
            w.Write(BlockTag);
            w.Write(16 + Samples * Samples * 4 + (holes ? HoleRow * Vertices : 0) + (b.Layers.Count > 0 ? 8 + layers : 0));
            w.Write(holes ? b.Flags | RftBlock.HasHoles : b.Flags & ~RftBlock.HasHoles);
            w.Write(b.X);
            w.Write(b.Y);
            w.Write(b.Seed);
            w.Write(MemoryMarshal.AsBytes(b.Heights.AsSpan()));
            if (holes)
                w.Write(b.Holes!);
            // (a block nobody has painted has no such part)
            if (b.Layers.Count == 0)
                continue;
            w.Write(LayerTag);
            w.Write(layers);
            w.Write(b.Layers.Count);
            foreach (var l in b.Layers)
            {
                w.Write(NameBytes(l.Name));
                w.Write(l.Weights);
            }
        }
        w.Flush();
        return to.ToArray();
    }

    private static byte[] NameBytes(string name)
    {
        var b = new byte[16];
        Encoding.Latin1.GetBytes(name.Length > 16 ? name[..16] : name, b);
        return b;
    }

    internal static string Name(ReadOnlySpan<byte> bytes)
    {
        int end = bytes.IndexOf((byte)0);
        return Encoding.Latin1.GetString(end < 0 ? bytes : bytes[..end]);
    }
}

/// <summary>
/// One 4800 × 4800 block: 244 × 244 heights (row = Z), an optional hole bit per vertex and the paint layers
/// (name + one weight byte per vertex) that the palette turns into materials.
/// </summary>
public sealed class RftBlock
{
    /// <summary>Flag 0x200: a hole mask follows the heights.</summary>
    public const uint HasHoles = 0x200;

    public uint Flags { get; init; }
    public required int X { get; init; }
    public required int Y { get; init; }
    /// <summary>u32 at block+12: what the random row of its grass and bushes begins with (<see cref="Levels.GroundPlants"/>, block+0x1FAC8 of the game).</summary>
    public uint Seed { get; init; }
    /// <summary>Stored heights, <see cref="RftFile.Samples"/>² (world Y = × <see cref="RftFile.HeightScale"/>).</summary>
    public required float[] Heights { get; init; }
    /// <summary>241 rows × 31 bytes, bit (c &amp; 7) of byte r·31 + c/8 = 1 → hole; null — none.</summary>
    public byte[]? Holes { get; set; }
    public required List<RftLayer> Layers { get; init; }
    public RftLayer? Layer(string name) => Layers.Find(l => string.Equals(l.Name, name, StringComparison.OrdinalIgnoreCase));
    /// <summary>Where the chunk starts in the file (for messages).</summary>
    public int Offset { get; init; }

    /// <summary>A block the game makes for a terrain cell with no block in the file: flat at height 0.</summary>
    public static RftBlock Flat(int bx, int by) => new()
    {
        X = bx, Y = by, Heights = new float[RftFile.Samples * RftFile.Samples], Layers = new(),
    };

    public bool IsHole(int r, int c) =>
        Holes != null && ((Holes[r * RftFile.HoleRow + (c >> 3)] >> (c & 7)) & 1) != 0;

    /// <summary>World Y of vertex (r, c), 0..240 each.</summary>
    public float VertexY(int r, int c) => Heights[(r + 1) * RftFile.Samples + c + 1] * RftFile.HeightScale;

    /// <summary>Vertex normal by the game's 3 × 3 Sobel filter (FUN_1001ab1b0).</summary>
    public (float X, float Y, float Z) Normal(int r, int c)
    {
        var h = Heights;
        int t = r * RftFile.Samples, m = (r + 1) * RftFile.Samples, b = (r + 2) * RftFile.Samples;
        const float f = RftFile.HeightScale / RftFile.Spacing * 0.125f;
        float nx = (h[m + c] * 2 + h[t + c] + h[b + c] - h[t + c + 2] - h[m + c + 2] * 2 - h[b + c + 2]) * f;
        float nz = (h[t + c + 1] * 2 + h[t + c] + h[t + c + 2] - h[b + c] - h[b + c + 1] * 2 - h[b + c + 2]) * f;
        float k = 1f / MathF.Sqrt(nx * nx + 1f + nz * nz);
        return (nx * k, k, nz * k);
    }

    internal static RftBlock Read(ReadOnlySpan<byte> d, int offset)
    {
        const int heightBytes = RftFile.Samples * RftFile.Samples * 4;
        const int holeBytes = RftFile.HoleRow * RftFile.Vertices;
        const int layerBytes = 16 + RftFile.Vertices * RftFile.Vertices;
        if (d.Length < 16 + heightBytes)
            throw new InvalidDataException($"Блок земли по смещению 0x{offset:X} короче карты высот");
        uint flags = BinaryPrimitives.ReadUInt32LittleEndian(d);
        int bx = BinaryPrimitives.ReadInt32LittleEndian(d[4..]);
        int by = BinaryPrimitives.ReadInt32LittleEndian(d[8..]);
        uint seed = BinaryPrimitives.ReadUInt32LittleEndian(d[12..]);
        var heights = MemoryMarshal.Cast<byte, float>(d.Slice(16, heightBytes)).ToArray();
        if (!BitConverter.IsLittleEndian)
            throw new PlatformNotSupportedException();
        int p = 16 + heightBytes;
        byte[]? holes = null;
        if ((flags & HasHoles) != 0)
        {
            holes = d.Slice(p, holeBytes).ToArray();
            p += holeBytes;
        }
        var layers = new List<RftLayer>();
        while (p + 8 <= d.Length)
        {
            uint tag = BinaryPrimitives.ReadUInt32LittleEndian(d[p..]);
            int size = BinaryPrimitives.ReadInt32LittleEndian(d[(p + 4)..]);
            if (size < 0 || p + 8 + size > d.Length)
                throw new InvalidDataException($"Блок земли 0x{offset:X}: обрезанный подблок");
            if (tag == RftFile.LayerTag && size >= 4)
            {
                int n = BinaryPrimitives.ReadInt32LittleEndian(d[(p + 8)..]);
                int r = p + 12;
                for (int i = 0; i < n && r + layerBytes <= p + 8 + size; i++, r += layerBytes)
                    layers.Add(new RftLayer(RftFile.Name(d.Slice(r, 16)), d.Slice(r + 16, layerBytes - 16).ToArray()));
            }
            p += 8 + size;
        }
        return new RftBlock { Flags = flags, X = bx, Y = by, Seed = seed, Heights = heights, Holes = holes, Layers = layers, Offset = offset };
    }
}

/// <summary>A paint layer of a block: a palette brush or material name and its weight (0..255) at each vertex.</summary>
public sealed record RftLayer(string Name, byte[] Weights);
