using System.Buffers.Binary;
using System.Numerics;
using Eck.Core.IO;

namespace Eck.Core.Formats.Rfc;

/// <summary>Known chunk types (from the game's RFC reader/writer, see docs/RESEARCH.md §4.4).</summary>
public static class RfcChunkTypes
{
    public const ushort Magic = 0xAFCF;
    public const ushort VersionCurrent = 0x3D23;
    public const ushort VersionOld = 0x3D21;

    public const uint LevelGrid = 0x3DED;
    public const uint Materials = 0xBA00;
    public const uint Material = 0xBA01;
    public const uint Nodes = 0x3D000000;
    public const uint Placements = 0x3DE10000;
    public const uint Placements2 = 0x3DE10100;
    public const uint ObjectDb = 0xDBC0;
    public const uint ObjectTemplates = 0xDBDB;
    public const uint ObjectStrings = 0xDBCD;
    public const uint ObjectInstances = 0xDBCE;
    public const uint ObjectInstance = 0xDB01;
    public const uint Environment = 0xEC00DC00;

    public const uint NodeGroup = 0x3D01;
    public const uint NodeMesh = 0x3D03;
    public const uint NodeLight = 0x3D06;
    public const uint Node08 = 0x3D08;
    public const uint Node0A = 0x3D0A;
    public const uint Node0C = 0x3D0C;

    public const uint MeshIndices = 0x3DC0;
    public const uint MeshTriangles = 0x3DC1;

    public static string Describe(uint type) => type switch
    {
        LevelGrid => "сетка уровня",
        Materials => "материалы",
        Material => "материал",
        Nodes => "узлы сцены",
        Placements or Placements2 => "расстановка объектов",
        ObjectDb => "база объектов",
        Environment => "окружение",
        NodeGroup => "узел-группа",
        NodeMesh => "сетка",
        NodeLight => "свет",
        _ => $"0x{type:X}",
    };
}

/// <summary>A chunk kept as raw bytes (unknown or not yet edited types).</summary>
public sealed class RfcRawChunk
{
    public RfcRawChunk(uint type, byte[] data)
    {
        Type = type;
        Data = data;
    }

    public uint Type { get; }
    public byte[] Data { get; set; }
}

/// <summary>Top-level item of an RFC file, in file order.</summary>
public abstract class RfcTopChunk
{
    public abstract uint Type { get; }
}

public sealed class RfcRawTopChunk(RfcRawChunk chunk) : RfcTopChunk
{
    public RfcRawChunk Chunk { get; } = chunk;
    public override uint Type => Chunk.Type;
}

/// <summary>0x3D000000: u32 count + node chunks.</summary>
public sealed class RfcNodesChunk : RfcTopChunk
{
    public override uint Type => RfcChunkTypes.Nodes;
    public List<RfcNode> Nodes { get; } = new();
}

/// <summary>0xBA00: u32 count + child chunks (0xBA01 materials).</summary>
public sealed class RfcMaterialsChunk : RfcTopChunk
{
    public override uint Type => RfcChunkTypes.Materials;
    /// <summary>Children inside the declared size, in order: <see cref="RfcMaterial"/> or <see cref="RfcRawChunk"/>.</summary>
    public List<object> Children { get; } = new();
    /// <summary>
    /// How much the stored count exceeds the children inside the chunk. In 9 game files the count also covers
    /// the next top-level chunk (the nodes), while the size covers only the materials; kept for an exact round trip.
    /// </summary>
    public int ExtraCount { get; set; }
}

/// <summary>
/// 0x3DE10000: u32 count + 0x3DE10100 records — the library objects placed in a level.
/// Checked over all 28 level files of Resource.rpk that have it (79 935 records): the count always matches,
/// the records fill the chunk exactly, every name is an object of Objlib.rpk.
/// </summary>
public sealed class RfcPlacementsChunk : RfcTopChunk
{
    public override uint Type => RfcChunkTypes.Placements;
    public List<RfcPlacement> Items { get; } = new();
}

/// <summary>
/// Level grid, chunk 0x3DED: u32 n; char wallSet[n][16]; u32 m; char floorSet[m][16]; u32 W; u32 H; u32 0; u32 600;
/// then three W×H arrays of u32, row-major (index = row·W + column). The game builds walls, floors and ceilings
/// of the cells from pieces of the sets (Resource.rpk/gews_*.rfc walls, gefs_*.rfc floors); a cell is 600 units
/// and its centre is ((column − W/2) + 0.5)·600, 0, ((row − H/2) + 0.5)·600 (docs/RESEARCH.md §4.9,
/// docs/LEVEL_FORMATS.md).
/// </summary>
public sealed class RfcGridChunk : RfcTopChunk
{
    public const float CellSize = 600f;

    public override uint Type => RfcChunkTypes.LevelGrid;
    public List<Name16> WallSets { get; } = new();
    public List<Name16> FloorSets { get; } = new();
    public int Width { get; set; }
    public int Height { get; set; }

    /// <summary>
    /// 0 in every level of the game. 600 here marks the old layout: reading it the game converts B and C
    /// (FUN_1001c7b80; docs/RESEARCH.md §4.9).
    /// </summary>
    public uint Reserved { get; set; }

    /// <summary>600 in every level: the game writes 0 and 600 and skips this value when reading.</summary>
    public uint Marker { get; set; } = 600;

    /// <summary>First array: bit 0x80000 — the cell is built; 4-bit wall kinds per side (bits 4·side).</summary>
    public uint[] Walls { get; set; } = [];

    /// <summary>Second array: 4-bit piece variants per side.</summary>
    public uint[] Variants { get; set; } = [];

    /// <summary>Third array: bits 0–3 wall set (15 — none), 4–7 floor set, 8–15 floor variant, 16 and up — special cells.</summary>
    public uint[] Sets { get; set; } = [];

    public int CellCount => Width * Height;

    /// <summary>Centre of a cell on the ground, game units (x, z).</summary>
    public System.Numerics.Vector2 CellCentre(int column, int row) =>
        new((column - Width / 2 + 0.5f) * CellSize, (row - Height / 2 + 0.5f) * CellSize);
}

/// <summary>3×3 rows + translation (12 floats) ↔ System.Numerics row-vector matrix (v' = v · M).</summary>
public static class RfcMatrix
{
    public static Matrix4x4 ToMatrix(float[] m) => new(
        m[0], m[1], m[2], 0,
        m[3], m[4], m[5], 0,
        m[6], m[7], m[8], 0,
        m[9], m[10], m[11], 1);

    public static float[] FromMatrix(Matrix4x4 v) =>
    [
        v.M11, v.M12, v.M13,
        v.M21, v.M22, v.M23,
        v.M31, v.M32, v.M33,
        v.M41, v.M42, v.M43,
    ];
}

/// <summary>
/// Level object database, chunk 0xDBC0 (docs/RESEARCH.md §4.8): the level's interactive objects — items, chests,
/// doors, levers, weapons, clothes — and invisible triggers (exits, arrival points, checkpoint, script zones).
/// Sub-chunks in file order: 0xDBDB the level's own templates (objdb.rdb format), 0xDBCD their strings
/// (objstrings.rdb format), 0xDBCE the instances. Templates and strings stay raw (their index kind is read by the
/// game and must not be recomputed); the instances are parsed. Checked: all 28 levels that have it rebuild byte for byte.
/// </summary>
public sealed class RfcObjectDbChunk : RfcTopChunk
{
    public override uint Type => RfcChunkTypes.ObjectDb;

    /// <summary>
    /// Sub-chunks in file order. The instance list keeps its place as an entry of type 0xDBCE whose data is not used:
    /// the writer puts <see cref="Instances"/> there.
    /// </summary>
    public List<RfcRawChunk> SubChunks { get; } = new();

    public List<RfcObjectInstance> Instances { get; } = new();

    /// <summary>The level's own templates (0xDBDB, objdb.rdb format), null if the chunk has none.</summary>
    public byte[]? Templates => SubChunks.FirstOrDefault(c => c.Type == RfcChunkTypes.ObjectTemplates)?.Data;

    /// <summary>Strings of the level's templates (0xDBCD, objstrings.rdb format), null if the chunk has none.</summary>
    public byte[]? Strings => SubChunks.FirstOrDefault(c => c.Type == RfcChunkTypes.ObjectStrings)?.Data;
}

/// <summary>
/// One object of the level database, chunk 0xDB01 (RFC version 0x3D23): u32 ref, u32 variant, u32 flags,
/// f32 rows[9] + f32 position[3] (like a placement, level space), u32 key, u32 field190 — 68 bytes — then optional
/// sub-chunks (0x3DE0ECAC poses of model nodes in level space, 0x3DE0ECDB cloth; kept raw).
/// </summary>
public sealed class RfcObjectInstance
{
    public const int Size = 68;
    public const uint LevelTemplateBit = 0x80000000;
    public const uint OtherBaseBit = 0x40000000;

    /// <summary>Template: bit 31 — the level's own (0xDBDB), bit 30 — a runtime base absent from the files, else objdb.rdb.</summary>
    public uint Ref { get; set; }
    /// <summary>
    /// Passed to the object factory; 0 for 97 %, 1 for 85 doors. For doors it is their lock and motor state:
    /// bit 0 = starts locked (+0x604), low byte = motor mode, high byte = motor counter (FUN_10014bf20;
    /// work/research/r2/REPORT.md §1.3, docs/ENTITY_SYSTEM.md). Other uses not known.
    /// </summary>
    public uint Variant { get; set; }
    /// <summary>Object flags (&amp; 0xB80000); only 0 and 0x80000 in the game files.</summary>
    public uint Flags { get; set; }
    public float[] Matrix { get; set; } = new float[12];
    /// <summary>Object field +0x17C; 0 in every level.</summary>
    public uint Key { get; set; }
    /// <summary>Object field +0x190; 0 in every level.</summary>
    public uint Field190 { get; set; }
    public List<RfcRawChunk> SubChunks { get; } = new();

    public uint TemplateId => Ref & 0x3FFFFFFF;
    public bool UsesLevelTemplate => (Ref & LevelTemplateBit) != 0;
    public bool UsesOtherBase => (Ref & (LevelTemplateBit | OtherBaseBit)) == OtherBaseBit;

    public Matrix4x4 LocalMatrix
    {
        get => RfcMatrix.ToMatrix(Matrix);
        set => Matrix = RfcMatrix.FromMatrix(value);
    }

    public Vector3 Position => new(Matrix[9], Matrix[10], Matrix[11]);

    public override string ToString() => $"{(UsesLevelTemplate ? "L" : UsesOtherBase ? "R" : "G")}{TemplateId} @ {Position}";
}

/// <summary>
/// One placed object, chunk 0x3DE10100: u32 flags, char name[16], f32 rows[9] + f32 position[3]
/// (same layout as <see cref="RfcNode.Matrix"/>), u32, u32 — 76 bytes — then optional sub-chunks
/// (0x3DE0ECAC, 0x3DE0ECDB; kept raw).
/// The matrix replaces the transform of the object's root node: library objects keep an authoring offset in the
/// root node and the level puts the object-space model (root transform removed) at this matrix
/// (checked on menuscene.rfc and the bounds of all Objlib objects, docs/RESEARCH.md §4.7).
/// </summary>
public sealed class RfcPlacement
{
    public const int Size = 76;

    /// <summary>+0: 0 in 95 % of the records, 0x80000 in ≈5 %, rarely 0x100000/0x180000/0x200000. Meaning unknown.</summary>
    public uint Flags { get; set; }
    /// <summary>Object name in Objlib.rpk (without ".rfc").</summary>
    public Name16 Name { get; set; }
    public float[] Matrix { get; set; } = new float[12];
    /// <summary>+68: 0 in almost all records (seven have 273/306/318). Meaning unknown.</summary>
    public uint Unknown68 { get; set; }
    /// <summary>+72: always 0 in the game files.</summary>
    public uint Unknown72 { get; set; }
    public List<RfcRawChunk> SubChunks { get; } = new();

    /// <summary>Transform in System.Numerics row-vector form (v' = v · M); setting it keeps the 3×4 part.</summary>
    public Matrix4x4 LocalMatrix
    {
        get => RfcMatrix.ToMatrix(Matrix);
        set => Matrix = RfcMatrix.FromMatrix(value);
    }

    public Vector3 Position => new(Matrix[9], Matrix[10], Matrix[11]);

    public override string ToString() => $"{Name} @ {Position}";
}

/// <summary>
/// Scene node. Matrix = 3×3 rotation rows + translation, local to the parent,
/// transform p' = x·row0 + y·row1 + z·row2 + t (checked on the human model: feet at y≈0, head at ≈179).
/// </summary>
public sealed class RfcNode
{
    public uint ChunkType { get; set; }
    public Name16 Name { get; set; }
    public uint Flags1 { get; set; }
    public uint Flags2 { get; set; }
    /// <summary>0 = data inline; otherwise a reference (not used by library objects).</summary>
    public uint Ref { get; set; }
    /// <summary>1-based index of the parent node in the same file, 0 = root.</summary>
    public uint Parent { get; set; }
    public float[] Matrix { get; set; } = new float[12];
    /// <summary>Half size of the bounding box.</summary>
    public Vector3 BoundsHalf { get; set; }
    /// <summary>Centre of the bounding box (local).</summary>
    public Vector3 BoundsCenter { get; set; }
    public float Radius { get; set; }
    public uint Unknown190 { get; set; }
    /// <summary>Type-specific bytes of non-mesh nodes (lights etc.), kept raw.</summary>
    public byte[] TypeData { get; set; } = [];
    public RfcMesh? Mesh { get; set; }
    /// <summary>Node sub-chunks (physics body 0x3DD0B001 and others), kept raw.</summary>
    public List<RfcRawChunk> SubChunks { get; } = new();

    /// <summary>Local transform in System.Numerics row-vector form (v' = v · M).</summary>
    public Matrix4x4 LocalMatrix => new(
        Matrix[0], Matrix[1], Matrix[2], 0,
        Matrix[3], Matrix[4], Matrix[5], 0,
        Matrix[6], Matrix[7], Matrix[8], 0,
        Matrix[9], Matrix[10], Matrix[11], 1);

    public override string ToString() => $"{Name} ({RfcChunkTypes.Describe(ChunkType)})";
}

/// <summary>A vertex data stream: id, format word, elements.</summary>
public sealed class RfcStream
{
    public uint Id { get; set; }
    public uint Format { get; set; }
    /// <summary>Number of elements (stored on disk as count − 1).</summary>
    public int Count { get; set; }
    public byte[] Data { get; set; } = [];

    /// <summary>Element size by format bits 16..23; 0 for unknown formats (none in 0.9.5.2g).</summary>
    public static int ElementSize(uint format) => (format & 0xFF0000) switch
    {
        0xF30000 => 12,
        0xF20000 => 8,
        0xB40000 => 4,
        0xA40000 => 32,
        _ => 0,
    };

    /// <summary>Index list that maps vertices to elements of this stream.</summary>
    public int ListId => (int)(Id & 0xFFFF);
    public bool IsPosition => (Format & 0xFF0000) == 0xF30000 && ListId == 1;
    public bool IsUv => (Format & 0xFF0000) == 0xF20000;

    public Vector3 Vec3(int i) => new(
        BinaryPrimitives.ReadSingleLittleEndian(Data.AsSpan(i * 12)),
        BinaryPrimitives.ReadSingleLittleEndian(Data.AsSpan(i * 12 + 4)),
        BinaryPrimitives.ReadSingleLittleEndian(Data.AsSpan(i * 12 + 8)));

    public Vector2 Vec2(int i) => new(
        BinaryPrimitives.ReadSingleLittleEndian(Data.AsSpan(i * 8)),
        BinaryPrimitives.ReadSingleLittleEndian(Data.AsSpan(i * 8 + 4)));
}

/// <summary>Material group of a mesh: vertex range and (from 0x3DC1) triangle range, both inclusive.</summary>
public sealed class RfcMeshGroup
{
    public uint Unknown0 { get; set; }
    public int FirstVertex { get; set; }
    public int LastVertex { get; set; }
    public Name16 Material { get; set; }
    public int FirstTriangle { get; set; }
    public int LastTriangle { get; set; }
}

/// <summary>Index list: one entry per vertex, pointing into the stream whose <see cref="RfcStream.ListId"/> matches.</summary>
public sealed class RfcIndexList
{
    public uint Id { get; set; }
    public int[] Indices { get; set; } = [];
    public int ListId => (int)(Id & 0xFFFF);
}

/// <summary>
/// Inline mesh (node type 0x3D03). Normals are not stored — the game computes them;
/// list 2 groups vertices that share a normal (smoothing), list 1 → positions, list 0x10 → UVs.
/// </summary>
public sealed class RfcMesh
{
    /// <summary>Present only when the file version is above 0x3D21.</summary>
    public uint Flags { get; set; }
    public List<RfcStream> Streams { get; } = new();
    public uint IndicesUnknown0 { get; set; }
    public int VertexCount { get; set; }
    public List<RfcMeshGroup> Groups { get; } = new();
    public List<RfcIndexList> Lists { get; } = new();
    public bool HasTriangles { get; set; }
    public uint TrianglesUnknown0 { get; set; }
    /// <summary>Vertex indices, 3 per triangle, counter-clockwise front faces (right-handed, Y up).</summary>
    public int[] Triangles { get; set; } = [];
    /// <summary>0x3DC2 / 0x3DC3 per-triangle data and others, kept raw.</summary>
    public List<RfcRawChunk> TriangleSubChunks { get; } = new();

    public bool WideIndices => VertexCount >= 0xFFFF;
    public int TriangleCount => Triangles.Length / 3;

    public RfcStream? PositionStream => Streams.FirstOrDefault(s => s.IsPosition);
    public RfcStream? UvStream => Streams.FirstOrDefault(s => s.IsUv);
    public RfcIndexList? List(int listId) => Lists.FirstOrDefault(l => l.ListId == listId);
}

/// <summary>Layer of a material record: kind (0x20000 diffuse "D", 0x200000 normal "N", …), colour, texture file name.</summary>
public readonly record struct RfcMaterialLayer(uint Kind, uint A, uint B, Vector4 Color, uint C, uint D, string Texture)
{
    public const uint KindDiffuse = 0x20000;
    public const uint KindNormal = 0x200000;
    public const uint KindSpecular = 0x40000;
    /// <summary>Opacity mask "O" (A8 texture), e.g. cobwebs: the only layer of such materials.</summary>
    public const uint KindOpacity = 0x400000;
    /// <summary>Kinds read from the exe's material loader (work/research/r4/REPORT.md §8.1).</summary>
    public const uint KindEmissive = 0x80000, KindReflection = 0x100000, KindDisplacement = 0x800000, KindGloss = 0x1000000;

    public string KindName => Kind switch
    {
        KindDiffuse => "цвет (D)",
        KindNormal => "нормали (N)",
        KindSpecular => "блеск (S)",
        KindDisplacement => "высоты (H)",
        KindGloss => "глянец (G)",
        KindReflection => "отражения (R)",
        KindEmissive => "свечение (E)",
        KindOpacity => "прозрачность (O)",
        _ => $"0x{Kind:X}",
    };
}

/// <summary>
/// Material record (same layout in RFC chunk 0xBA01 and in .rml libraries):
/// 184-byte header (colours, flags — not decoded yet) + layers of 56 bytes
/// {u32 kind, u32 size=56, u32, u32, f32 colour[4], u32, u32, char texture[16]}.
/// Checked on all 7 639 records of the game.
/// </summary>
public sealed class RfcMaterial
{
    public const int HeaderSize = 184;
    public const int LayerSize = 56;

    public RfcMaterial(Name16 name, byte[] record)
    {
        Name = name;
        Record = record;
        Layers = ParseLayers(record);
    }

    public Name16 Name { get; }
    /// <summary>Raw record (header + layers) as stored; written back unchanged.</summary>
    public byte[] Record { get; }
    public IReadOnlyList<RfcMaterialLayer> Layers { get; }

    public string? DiffuseTexture =>
        Layers.FirstOrDefault(l => l.Kind == RfcMaterialLayer.KindDiffuse && l.Texture.Length > 0).Texture;

    /// <summary>
    /// Plain colour of the material: header floats 4–7 (RGBA). Checked on common.rml: _black 0, _dark 0.02,
    /// stone and wood materials 0.55–0.71 grey; materials without any texture layer (_black, _dark, black) are
    /// drawn with it.
    /// </summary>
    public Vector4 DiffuseColor => Record.Length >= 32
        ? new Vector4(BitConverter.ToSingle(Record, 16), BitConverter.ToSingle(Record, 20), BitConverter.ToSingle(Record, 24), BitConverter.ToSingle(Record, 28))
        : Vector4.One;

    private float F(int offset) => Record.Length >= offset + 4 ? BitConverter.ToSingle(Record, offset) : 0f;
    private uint U(int offset) => Record.Length >= offset + 4 ? BitConverter.ToUInt32(Record, offset) : 0u;

    // Header fields the game's shaders get (exe: load FUN_10006cc60, upload FUN_1001fed00; r4 §8.1, VERIFIED there)

    /// <summary>What the surface shines with by itself (sRGB, header +0x00), multiplied by its layer «свечение»: bulbs, embers, crystals.</summary>
    public Vector3 EmissiveColor => new(F(0x00), F(0x04), F(0x08));
    /// <summary>The material shines by itself (material flag 8).</summary>
    public bool Shines => (MaterialFlags & 8) != 0;
    /// <summary>Light falls on it (material flags 1, 2); without it a material shows nothing but its own glow: the black tops of the walls stay black under the sun, whatever their specular colour says.</summary>
    public bool Lit => (MaterialFlags & 3) != 0;

    /// <summary>Specular colour (sRGB, header +0x20): F0 = linear(colour) × <see cref="SpecularLevel"/>.</summary>
    public Vector3 SpecularColor => new(F(0x20), F(0x24), F(0x28));
    /// <summary>Gloss (+0x3c): roughness = 1 − gloss × (gloss map or 1).</summary>
    public float Gloss => F(0x3C);
    /// <summary>Specular level (+0x40).</summary>
    public float SpecularLevel => F(0x40);
    /// <summary>
    /// Blend word (+0x44): bits 8–11 source factor, bits 0–3 destination factor (indices into
    /// <see cref="GameBlendFactors"/>), 0x4000 alpha test. See <see cref="BlendFactors"/>.
    /// </summary>
    public uint BlendFlags => U(0x44);

    /// <summary>
    /// The game's blend factor table (VA 0x1002ae220, read 2026-12-21): GL_ZERO, GL_ONE, GL_SRC_ALPHA,
    /// GL_ONE_MINUS_SRC_ALPHA, GL_SRC_COLOR, GL_ONE_MINUS_SRC_COLOR, GL_DST_ALPHA, GL_ONE_MINUS_DST_ALPHA, GL_DST_COLOR,
    /// GL_ONE_MINUS_DST_COLOR.
    /// </summary>
    public static readonly int[] GameBlendFactors = [0, 1, 0x302, 0x303, 0x300, 0x301, 0x304, 0x305, 0x306, 0x307];

    /// <summary>
    /// The material's glBlendFunc factors, or null when the game draws it without blending. FUN_100073e90: the word
    /// with (w &amp; 0x3F0F) == 0x100 (one, zero) turns blending off, any other calls glBlendFunc(table[w &gt;&gt; 8 &amp; 15],
    /// table[w &amp; 15]). The game's data: 0x100 on almost every material, 0x203 (source alpha, one minus source alpha)
    /// on soot, hay and sewer decals, 0x103 (one, one minus source alpha) on dark masks and glass. The word 0 (only the
    /// hidden "_null" materials) would blend with (zero, zero), it is taken as opaque here.
    /// </summary>
    public (int Src, int Dst)? BlendFactors => BlendFactorsOf(BlendFlags);

    public static (int Src, int Dst)? BlendFactorsOf(uint word)
    {
        uint w = word & 0x3F0F;
        if (w is 0x100 or 0)
            return null;
        static int Factor(uint i) => i < GameBlendFactors.Length ? GameBlendFactors[i] : 0;
        return (Factor((w >> 8) & 0xF), Factor(w & 0xF));
    }

    /// <summary>
    /// Blend word bit 0x4000: the game queues the material as alpha-tested (r4 §2, material +0x1cc &amp; 0x8000) and its
    /// shader drops texels of the colour texture with alpha &lt; 0.5 (only when there is a colour texture).
    /// </summary>
    public bool AlphaTested => (BlendFlags & 0x4000) != 0;
    /// <summary>Material flags (+0x48): which texture kinds it uses.</summary>
    public uint MaterialFlags => U(0x48);
    /// <summary>Shading type (+0x50, low byte): 0 old model, 1 standard, 3 hair, 5 skin …</summary>
    public int ShadingType => (int)(U(0x50) & 0xFF);
    /// <summary>
    /// Subsurface colour (+0x6c, sRGB); not zero → the skin model, whatever the shading type (FUN_1001fed00): that share of the
    /// diffuse colour is lit through, round the edge of the light. Skin of people and creatures, wax, marble busts, ceramics.
    /// </summary>
    public Vector3 SssColor => new(F(0x6C), F(0x70), F(0x74));
    /// <summary>How blurred the relief is for that light (+0x78; skinhuman 1, creatures 2–4): the game reads the normal map this many levels down, and one more.</summary>
    public float SssBlur => F(0x78);
    /// <summary>Options (+0x4c): 0x100000 relief self-shadow from the height map (quality ≥ 5), 0x7000 dirt mode, …</summary>
    public uint Options => U(0x4C);
    public const uint OptionReliefShadow = 0x100000;
    /// <summary>
    /// The relief self-shadow's two values (+0x5c, +0x60): the game's shader gets DspSdw.x = first × 0.004 (the step
    /// along the light in texture space) and DspSdw.z = second × 0.05 (a lift of the surface's own height); the game
    /// floor +uw01_fl00 has (0.5, 0.5).
    /// </summary>
    public Vector2 ReliefShadow => new(F(0x5C), F(0x60));
    /// <summary>
    /// The height layer's scale (its float at layer +0xc; floor 0.6, walls 0.5–1.0): the parallax gets
    /// MatDsp = round(50 × scale) × 3e-5 (exe FUN_1001fed00, constant 3e-5 read 2026-12-21); 0 or less → the height
    /// map only feeds the self-shadow.
    /// </summary>
    public float DisplacementScale =>
        Layers.FirstOrDefault(l => l.Kind == RfcMaterialLayer.KindDisplacement && l.Texture.Length > 0) is { Texture: not null } layer
            ? BitConverter.Int32BitsToSingle((int)layer.B) : 0f;

    public string? Texture(uint kind) => Layers.FirstOrDefault(l => l.Kind == kind && l.Texture.Length > 0).Texture;

    /// <summary>Opacity mask of a material without a colour texture (cobwebs and the like).</summary>
    public string? OpacityTexture =>
        Layers.FirstOrDefault(l => l.Kind == RfcMaterialLayer.KindOpacity && l.Texture.Length > 0).Texture;

    public static IReadOnlyList<RfcMaterialLayer> ParseLayers(byte[] record)
    {
        if (record.Length < HeaderSize)
            throw new EckFormatException($"Запись материала короче заголовка: {record.Length} байт");
        var list = new List<RfcMaterialLayer>();
        int p = HeaderSize;
        while (p < record.Length)
        {
            var r = new SpanReader(record, p);
            uint kind = r.U32(), size = r.U32();
            if (size != LayerSize || p + LayerSize > record.Length)
                throw new EckFormatException($"Неверный слой материала (вид {kind:X}, размер {size})", p);
            uint a = r.U32(), b = r.U32();
            var color = new Vector4(r.F32(), r.F32(), r.F32(), r.F32());
            uint c = r.U32(), d = r.U32();
            var tex = r.Name16().Text;
            list.Add(new RfcMaterialLayer(kind, a, b, color, c, d, tex));
            p += LayerSize;
        }
        return list;
    }

    public override string ToString() => Name.Text;
}

/// <summary>Parsed RFC file. Unknown parts are kept raw so <see cref="RfcWriter"/> reproduces the file byte for byte.</summary>
public sealed class RfcFile
{
    public ushort Version { get; set; } = RfcChunkTypes.VersionCurrent;
    public List<RfcTopChunk> Chunks { get; } = new();
    /// <summary>Bytes after the last whole chunk (none in the game files), kept for the round trip.</summary>
    public byte[] Trailing { get; set; } = [];

    public IEnumerable<RfcNode> Nodes => Chunks.OfType<RfcNodesChunk>().SelectMany(c => c.Nodes);

    /// <summary>Objects placed in a level (empty for library objects or when the chunk was kept raw).</summary>
    public IEnumerable<RfcPlacement> Placements => Chunks.OfType<RfcPlacementsChunk>().SelectMany(c => c.Items);

    /// <summary>The level grid (walls and floors), null for models and levels without one.</summary>
    public RfcGridChunk? Grid => Chunks.OfType<RfcGridChunk>().FirstOrDefault();

    /// <summary>The level object database (items, doors, triggers), null for models and when the chunk was kept raw.</summary>
    public RfcObjectDbChunk? ObjectDb => Chunks.OfType<RfcObjectDbChunk>().FirstOrDefault();

    public IEnumerable<RfcMaterial> Materials =>
        Chunks.OfType<RfcMaterialsChunk>().SelectMany(c => c.Children.OfType<RfcMaterial>());

    public RfcMaterial? FindMaterial(string name) =>
        Materials.FirstOrDefault(m => string.Equals(m.Name.Text, name, StringComparison.OrdinalIgnoreCase));

    public bool IsLevel => Chunks.Any(c => c.Type is RfcChunkTypes.LevelGrid or RfcChunkTypes.Placements or RfcChunkTypes.Placements2);
}
